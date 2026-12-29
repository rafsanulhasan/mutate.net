using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>
/// Compiles the assemblies of a sandbox to machine code ahead of time (ReadyToRun), so that a new test process does not
/// compile the test framework, the tests and the code under test again.
/// </summary>
/// <remarks>
/// <para>
/// A static mutant needs a process of its own, and most of the processor time of such a process goes to the just-in-time
/// compiler. The compiler for ahead of time is crossgen2, the one <c>dotnet publish</c> uses for <c>PublishReadyToRun</c>: a
/// NuGet package that is used from NuGet's folder when it is there and else restored once to the cache folder.
/// </para>
/// <para>
/// The code behaves the same: the intermediate language stays in the file, and the runtime falls back to it for whatever
/// was not compiled and for methods that run often. Everything here is optional. Without the package (no network), or for an
/// assembly that cannot be compiled, the tests run as before.
/// </para>
/// </remarks>
public sealed class Precompiler
{
    /// <summary>What the compiler needs for one assembly, about.</summary>
    private const long CompilerMemory = 250L * 1024 * 1024;

    /// <summary>How long restoring the package may take before the run goes on without it.</summary>
    internal static readonly TimeSpan RestoreTimeout = TimeSpan.FromSeconds(60);

    /// <summary>How long after a failed restore the next run tries again.</summary>
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromDays(1);

    private const long DefaultCacheLimit = 512L * 1024 * 1024;
    private const string CoreFramework = "Microsoft.NETCore.App";

    private static readonly string[] s_compilerNames = ["crossgen2", "crossgen2.exe", "crossgen2.dll"];

    private readonly string _cache;
    private readonly string _dotnet;
    private readonly string _packages;
    private readonly long _cacheLimit;
    private readonly TimeProvider _time;
    // Several sandboxes hold the same assemblies: each is compiled once.
    private readonly ConcurrentDictionary<string, Lazy<bool>> _compiled = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<string?>> _compilers = new(StringComparer.Ordinal);
    private readonly Lazy<IReadOnlyList<Runtime>> _runtimes;

    /// <summary>Creates a precompiler with its cache in the current user's local data folder.</summary>
    public Precompiler()
        : this(Defaults(Environment.GetEnvironmentVariable, f => Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify)))
    {
    }

    private Precompiler((string Cache, string Dotnet, string Packages) places)
        : this(places.Cache, places.Dotnet, places.Packages, DefaultCacheLimit, TimeProvider.System)
    {
    }

    internal Precompiler(string cache, string dotnet, string packages, long cacheLimit, TimeProvider time)
    {
        _cache = cache;
        _dotnet = dotnet;
        _packages = packages;
        _cacheLimit = cacheLimit;
        _time = time;
        _runtimes = new Lazy<IReadOnlyList<Runtime>>(() => Runtimes(Run(_dotnet, ["--list-runtimes"], RestoreTimeout).Output));
    }

    /// <summary>The cache, the dotnet to ask and the folder of NuGet's packages when nobody says otherwise.</summary>
    internal static (string Cache, string Dotnet, string Packages) Defaults(Func<string, string?> variable, Func<Environment.SpecialFolder, string> folder) =>
    (
        Path.Combine(folder(Environment.SpecialFolder.LocalApplicationData), "mutate.net", "precompiled"),
        "dotnet",
        variable("NUGET_PACKAGES") is { Length: > 0 } packages ? packages : Path.Combine(folder(Environment.SpecialFolder.UserProfile), ".nuget", "packages"));

    /// <summary>
    /// Compiles the assemblies next to <paramref name="testApplication"/>, a test application in a sandbox. Returns how many
    /// were replaced by a compiled one; a file that is a hard link to the user's build output is replaced, never written to.
    /// </summary>
    public int Compile(string testApplication) => ForEachAssembly(testApplication, _ => true, (file, cached) =>
    {
        string replacement = file + ".mutate";
        File.Copy(cached, replacement, overwrite: true);
        File.Move(replacement, file, overwrite: true);
    });

    /// <summary>
    /// Compiles what the sandboxes of <paramref name="testApplications"/> will hold into the cache, while the mutants are
    /// still being placed and most cores are idle. Changes nothing next to the applications. <paramref name="mutated"/> are
    /// the names of the assemblies that mutants go into: those are different in the sandbox.
    /// </summary>
    public Task PrepareAsync(IReadOnlyList<string> testApplications, IReadOnlyCollection<string> mutated) => Task.Run(() =>
    {
        foreach (string application in testApplications.Where(a => !WasmTestApplication.Is(a)))
        {
            ForEachAssembly(application, file => !mutated.Contains(Path.GetFileNameWithoutExtension(file), StringComparer.OrdinalIgnoreCase), static (_, _) => { });
        }
    });

    private int ForEachAssembly(string testApplication, Func<string, bool> wanted, Action<string, string> use)
    {
        try
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(testApplication))!;
            if (Framework(Path.ChangeExtension(testApplication, ".runtimeconfig.json")) is not { } framework
                || Best(_runtimes.Value, CoreFramework, framework) is not { } runtime
                || Target.Current is not { } target
                || _compilers.GetOrAdd(runtime.Version, v => new Lazy<string?>(() => FindCompiler(v, target))).Value is not { } compiler)
            {
                return 0;
            }

            Directory.CreateDirectory(_cache);
            string[] references =
            [
                Path.Combine(directory, "*.dll"),
                .. _runtimes.Value.Where(r => r.Major == runtime.Major && (r.Name != CoreFramework || r == runtime)).Select(r => Path.Combine(r.Directory, "*.dll")),
            ];
            int count = 0;
            // The compiler has threads of its own, but loads its references on one.
            Parallel.ForEach(
                Directory.EnumerateFiles(directory).Where(f => Path.GetExtension(f) == ".dll" && wanted(f)).ToList(),
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, HostMemory.ProcessesThatFit(CompilerMemory)) },
                file =>
                {
                    if (CanCompile(file, target) && CompileFile(file, compiler, runtime.Version, target, references) is { } cached)
                    {
                        use(file, cached);
                        Interlocked.Increment(ref count);
                    }
                });
            Prune();
            return count;
        }
        catch (AggregateException all)
        {
            all.Handle(e => e is IOException or UnauthorizedAccessException);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>The compiled assembly in the cache, or null when it cannot be compiled.</summary>
    private string? CompileFile(string file, string compiler, string version, Target target, string[] references)
    {
        string cached = Path.Combine(_cache, Key(File.ReadAllBytes(file), version, target) + ".dll");
        bool there = _compiled.GetOrAdd(cached, _ => new Lazy<bool>(() =>
        {
            if (File.Exists(cached))
            {
                // Says that it is still in use.
                File.SetLastWriteTimeUtc(cached, _time.GetUtcNow().UtcDateTime);
                return true;
            }

            string temporary = cached + "." + Guid.NewGuid().ToString("N");
            string[] args = [file, "-o", temporary, .. references.SelectMany(r => new[] { "-r", r }), "--targetos:" + target.Os, "--targetarch:" + target.Architecture, "-O"];
            (int exitCode, _) = Path.GetExtension(compiler) == ".dll" ? Run(_dotnet, [compiler, .. args], RestoreTimeout) : Run(compiler, args, RestoreTimeout);
            if (exitCode != 0 || !File.Exists(temporary))
            {
                File.Delete(temporary);
                return false;
            }

            try
            {
                File.Move(temporary, cached);
            }
            catch (IOException) when (File.Exists(cached))
            {
                // Another run was faster, and Windows does not replace a file that it still reads.
                File.Delete(temporary);
            }

            return true;
        })).Value;
        return there ? cached : null;
    }

    internal static string Key(byte[] content, string version, Target target)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(content);
        hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"|{version}|{target.Rid}"));
        return Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 16));
    }

    /// <summary>True for an assembly of intermediate language alone that runs on <paramref name="target"/>.</summary>
    internal static bool CanCompile(string file, Target target)
    {
        try
        {
            using var reader = new PEReader(File.OpenRead(file));
            if (reader.PEHeaders is not { CorHeader: { } cor, CoffHeader: { } coff } || cor.ManagedNativeHeaderDirectory.Size != 0
                || !cor.Flags.HasFlag(CorFlags.ILOnly) || cor.Flags.HasFlag(CorFlags.Requires32Bit))
            {
                return false;
            }

            return coff.Machine == Machine.I386 || coff.Machine == target.Machine;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>The compiler that belongs to a runtime: from NuGet's folder, from the cache or restored now; null when there is none.</summary>
    private string? FindCompiler(string version, Target target)
    {
        string package = $"microsoft.netcore.app.crossgen2.{target.Rid}";
        string own = Path.Combine(_cache, "crossgen2");
        if (Compiler(Path.Combine(_packages, package, version)) is { } shared)
        {
            return shared;
        }

        if (Compiler(Path.Combine(own, package, version)) is { } restored)
        {
            return restored;
        }

        string failed = Path.Combine(own, $"{package}.{version}.failed");
        if (File.Exists(failed) && _time.GetUtcNow() - File.GetLastWriteTimeUtc(failed) < RetryAfter)
        {
            return null;
        }

        string project = Path.Combine(own, $"restore-{version}-{target.Rid}", "crossgen2.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        File.WriteAllText(project, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>netstandard2.0</TargetFramework>
                <DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
              <ItemGroup>
                <PackageDownload Include="{package}" Version="[{version}]" />
              </ItemGroup>
            </Project>
            """);
        Run(_dotnet, ["restore", project, "-nologo", "-v:q", "-p:RestorePackagesPath=" + own, "-p:ImportDirectoryBuildProps=false", "-p:ImportDirectoryBuildTargets=false", "-p:ImportDirectoryPackagesProps=false"], RestoreTimeout);
        string? compiler = Compiler(Path.Combine(own, package, version));
        if (compiler is null)
        {
            File.WriteAllText(failed, "");
            File.SetLastWriteTimeUtc(failed, _time.GetUtcNow().UtcDateTime);
        }

        return compiler;
    }

    /// <summary>The compiler in a folder of the package; up to .NET 8 a library that dotnet runs.</summary>
    private static string? Compiler(string package) =>
        // NuGet writes the .nupkg.metadata file last, when the package is complete.
        !File.Exists(Path.Combine(package, ".nupkg.metadata"))
            ? null
            : s_compilerNames.Select(name => Path.Combine(package, "tools", name)).FirstOrDefault(File.Exists);

    /// <summary>Deletes the assemblies that were used longest ago, until the rest fit in the limit, and what a stopped run left half done.</summary>
    private void Prune()
    {
        DateTime old = _time.GetUtcNow().UtcDateTime - TimeSpan.FromHours(1);
        FileInfo[] files = new DirectoryInfo(_cache).GetFiles();
        foreach (FileInfo unfinished in files.Where(f => Path.GetFileNameWithoutExtension(f.Name).EndsWith(".dll", StringComparison.Ordinal) && f.LastWriteTimeUtc < old))
        {
            unfinished.Delete();
        }

        long total = 0;
        foreach (FileInfo file in files.Where(f => f.Extension == ".dll").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            total += file.Length;
            if (total > _cacheLimit)
            {
                file.Delete();
                _compiled.TryRemove(file.FullName, out _);
            }
        }
    }

    /// <summary>The version of .NET a test application asks for, or null when it cannot be read.</summary>
    internal static string? Framework(string runtimeConfig)
    {
        if (!File.Exists(runtimeConfig))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(runtimeConfig));
            JsonElement options = document.RootElement.GetProperty("runtimeOptions");
            JsonElement[] frameworks = options.TryGetProperty("framework", out JsonElement one)
                ? [one]
                : [.. options.GetProperty("frameworks").EnumerateArray()];
            // Another framework alone (ASP.NET Core) has the version of the .NET it is part of.
            return frameworks.MaxBy(f => f.GetProperty("name").GetString() == CoreFramework).GetProperty("version").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The lines of <c>dotnet --list-runtimes</c>, such as <c>Microsoft.NETCore.App 10.0.1 [/usr/share/dotnet/shared/Microsoft.NETCore.App]</c>.</summary>
    internal static IReadOnlyList<Runtime> Runtimes(string output)
    {
        var runtimes = new List<Runtime>();
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ', 3);
            if (parts is [var name, var version, ['[', .. var folder, ']']] && Major(version) is { } major)
            {
                runtimes.Add(new Runtime(name, version, major, Path.Combine(folder, version)));
            }
        }

        return runtimes;
    }

    /// <summary>The runtime an application that asks for <paramref name="wanted"/> gets: the last listed of the same major version.</summary>
    internal static Runtime? Best(IReadOnlyList<Runtime> runtimes, string name, string wanted) =>
        // dotnet lists them from old to new.
        runtimes.LastOrDefault(r => r.Name == name && r.Major == Major(wanted));

    private static int? Major(string version) =>
        int.TryParse(version.AsSpan(0, Math.Max(0, version.IndexOf('.', StringComparison.Ordinal))), NumberStyles.None, CultureInfo.InvariantCulture, out int major) ? major : null;

    internal static (int ExitCode, string Output) Run(string program, string[] args, TimeSpan timeout)
    {
        var info = new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        TestProjects.SetEnvironment(info.Environment);
        try
        {
            using Process process = Process.Start(info)!;
            HostMemory.EndFirst(process.Id);
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                process.Kill(entireProcessTree: true);
                return (-1, "");
            }

            // A build server that dotnet leaves behind can hold the pipe open: what was asked for is in it by now.
            Task.WaitAll([output, error], TimeSpan.FromSeconds(5));
            return (process.ExitCode, output.IsCompletedSuccessfully ? output.Result : "");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (-1, "");
        }
    }

    /// <summary>A shared framework that is installed.</summary>
    internal sealed record Runtime(string Name, string Version, int Major, string Directory);

    /// <summary>What to compile for.</summary>
    internal sealed record Target(string Os, string Architecture, string Rid, Machine Machine)
    {
        /// <summary>This machine; null where the compiler has no package.</summary>
        public static Target? Current { get; } = For(
            OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : null,
            RuntimeInformation.OSArchitecture,
            RuntimeInformation.RuntimeIdentifier);

        internal static Target? For(string? os, Architecture architecture, string runtimeIdentifier)
        {
            (string Name, Machine Machine)? processor = architecture switch
            {
                System.Runtime.InteropServices.Architecture.X64 => ("x64", Machine.Amd64),
                System.Runtime.InteropServices.Architecture.Arm64 => ("arm64", Machine.Arm64),
                _ => null,
            };
            if (os is null || processor is not { } p)
            {
                return null;
            }

            bool musl = runtimeIdentifier.Contains("musl", StringComparison.Ordinal) || runtimeIdentifier.StartsWith("alpine", StringComparison.Ordinal);
            string system = os switch { "windows" => "win", "linux" when musl => "linux-musl", _ => os };
            return new Target(os, p.Name, $"{system}-{p.Name}", p.Machine);
        }
    }
}
