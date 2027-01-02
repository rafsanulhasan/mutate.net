using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Mtp.Dependencies;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;

namespace MutateNet.Cli;

/// <summary>What stored verdicts depend on: a verdict is reused only while all of it stays the same.</summary>
/// <param name="directory">The project's folder.</param>
/// <param name="leaveOut">The run's own files: output, settings and the incremental file.</param>
internal sealed class VerdictInputs(string directory, IReadOnlyList<string> leaveOut)
{
    private readonly Lazy<string?> _repository = new(() => ProjectFiles.Hash(RepositoryOf(directory) ?? directory, leaveOut));

    /// <summary>The files that say nothing about the tests of a run.</summary>
    public static IReadOnlyList<string> OwnFiles(string outputDirectory, string? incrementalPath, string baseDirectory, IEnumerable<string?> others)
    {
        string[] settings = Directory.Exists(baseDirectory)
            ? [.. Directory.EnumerateFiles(baseDirectory, "mutate*").Where(f => Path.GetExtension(f) is ".json" or ".toon")]
            : [];
        return [outputDirectory, .. settings, .. others.Append(incrementalPath).OfType<string>()];
    }

    /// <summary>Reads what the tests of a .NET application can reach, in the background.</summary>
    public Task<ITestDependencies?> OfApplication(string testApplication) =>
        Task.Run<ITestDependencies?>(() => TestDependencies.Load(testApplication, RepositoryOf(directory), () => _repository.Value));

    /// <summary>
    /// What all tests of a project in another language depend on, as one hash, or null when that cannot be told. No language but
    /// .NET says what a test reaches, so any change to the project's files, packages, tools or test options counts for all of them.
    /// </summary>
    public async Task<string?> OfProjectAsync(ILanguageModule module, IReadOnlyList<string> options, CancellationToken cancellationToken)
    {
        (string Program, string[] Arguments)[]? tools = module switch
        {
            JavaScriptLanguageModule js => [(js.Engine.NodePath, ["--version"])],
            RustLanguageModule rust => [(rust.Engine.CargoPath, ["--version", "--verbose"]), (Beside(rust.Engine.CargoPath, "rustc"), ["--version", "--verbose"])],
            GoLanguageModule go => [(go.Engine.GoPath, ["env", "GOVERSION", "GOOS", "GOARCH", "GOFLAGS", "CGO_ENABLED"])],
            // The packages of the environment too: a requirements file need not name their versions.
            PythonLanguageModule python => [(python.Engine.PythonPath, ["-c", "import sys, importlib.metadata as m; print(sys.version); print(sorted({(d.metadata['Name'] or '', d.version) for d in m.distributions()}))"])],
            JavaLanguageModule java => [(java.Engine.JavaPath, ["-version"])],
            PhpLanguageModule php => [(php.Engine.PhpPath, ["-v"]), (php.Engine.PhpPath, ["-m"])],
            CppLanguageModule cpp => [(cpp.Engine.CMakePath, ["--version"]), (Environment.GetEnvironmentVariable("CC") ?? "cc", ["--version"]), (Environment.GetEnvironmentVariable("CXX") ?? "c++", ["--version"])],
            _ => null,
        };
        if (tools is null)
        {
            return null;
        }

        Task<string?> files = Task.Run(() => ProjectFiles.Hash(directory, leaveOut), cancellationToken);
        try
        {
            ProcessResult[] versions = await Task.WhenAll(tools.Select(t => ProcessRunner.RunAsync(t.Program, t.Arguments, directory, null, TimeSpan.FromSeconds(30), cancellationToken)));
            return await files is { } hash && versions.All(v => v.ExitCode == 0)
                ? ResultCache.HashText(string.Join('\0', [CliApp.Version, Environment.OSVersion.Platform.ToString(), hash, .. versions.Select(v => v.Output + v.Error), .. options]))
                : null;
        }
        catch (InvalidOperationException)
        {
            // A tool that does not start says no version.
            return null;
        }
        finally
        {
            // Nothing of the project is open any more when this returns: on Windows nobody could delete or move the file that is being read.
            await ((Task)files).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>The source file of each mutant, as a full path.</summary>
    public static IReadOnlyDictionary<int, string> FilesOf(IEnumerable<MutationBuildResult> results) => results
        .SelectMany(r => r.Mutants.Select(m => (m.Id, File: Path.GetFullPath(Path.Combine(Path.GetDirectoryName(r.ProjectPath)!, m.FilePath)))))
        .ToDictionary(m => m.Id, m => m.File);

    private static string Beside(string program, string other)
    {
        string path = Path.Combine(Path.GetDirectoryName(program) ?? "", other + Path.GetExtension(program));
        return File.Exists(path) ? path : other;
    }

    /// <summary>The folder of the git repository that holds a folder; null outside one.</summary>
    internal static string? RepositoryOf(string folder)
    {
        for (string? at = Path.GetFullPath(folder); at is not null; at = Path.GetDirectoryName(at))
        {
            if (Path.Exists(Path.Combine(at, ".git")))
            {
                return at;
            }
        }

        return null;
    }
}
