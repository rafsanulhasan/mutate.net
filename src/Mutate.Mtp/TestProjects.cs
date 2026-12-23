using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace MutateNet.Mtp;

/// <summary>Finds and builds the test projects for a project under test.</summary>
public static class TestProjects
{
    private static readonly string[] s_skippedDirectories = ["bin", "obj", "node_modules", ".git", ".vs", ".mutate"];

    /// <summary>
    /// Finds the test projects that reference <paramref name="projectPath"/> under the folder above the project's
    /// folder (where sibling src/ and tests/ folders usually meet), up to four levels down, skipping build output.
    /// Another layer of the solution references the project too, so only those that look like test projects count.
    /// When none does (its test packages can come from an imported file), every referencing project is returned.
    /// </summary>
    public static IReadOnlyList<string> Find(string projectPath, Action<string>? log = null)
    {
        string project = Path.GetFullPath(projectPath);
        string projectDirectory = Path.GetDirectoryName(project)!;
        string root = Path.GetDirectoryName(projectDirectory) ?? projectDirectory;
        if (Path.GetFileName(root) is "src" or "source" && Path.GetDirectoryName(root) is { } above)
        {
            root = above;
        }

        var found = new List<string>();
        foreach (string candidate in Enumerate(root, depth: 4))
        {
            if (!string.Equals(candidate, project, StringComparison.OrdinalIgnoreCase) && References(candidate, project))
            {
                found.Add(candidate);
            }
        }

        found.Sort(StringComparer.Ordinal);
        List<string> tests = found.FindAll(HoldsTests);
        if (tests.Count == 0)
        {
            if (found.Count > 0)
            {
                log?.Invoke($"no project that references {Path.GetFileName(project)} looks like a test project; trying all of them");
            }

            return found;
        }

        foreach (string other in found.Except(tests))
        {
            log?.Invoke($"not a test project: {other} (pass it with --test-project if it is one)");
        }

        return tests;
    }

    /// <summary>
    /// Builds a test project and returns its output assembly (<c>TargetPath</c>). Global properties such as
    /// Configuration are passed through, so the test project builds against the same configuration that was mutated.
    /// </summary>
    public static async Task<string> BuildAsync(string testProjectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken, Action<string>? log = null)
    {
        // -getProperty alone only evaluates the project; -t:Build makes it build and then report the path.
        var args = new List<string> { "build", testProjectPath, "-nologo", "-v:q", "-t:Build", "-getProperty:TargetPath" };
        args.AddRange(properties.Select(p => $"-p:{p.Key}={p.Value}"));
        log?.Invoke("dotnet " + string.Join(' ', args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a)));
        (int exitCode, string output) = await RunAsync("dotnet", args, cancellationToken).ConfigureAwait(false);
        if (log is not null)
        {
            foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                log("  " + line);
            }
        }

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? targetPath = lines.LastOrDefault(l => l.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || l.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (exitCode == 0 && targetPath is null && !properties.ContainsKey("TargetFramework"))
        {
            // A project with several target frameworks has no single TargetPath: one has to be chosen.
            (_, string frameworks) = await RunAsync("dotnet", ["msbuild", testProjectPath, "-nologo", "-getProperty:TargetFrameworks"], cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(
                $"{Path.GetFileName(testProjectPath)} targets several frameworks ({frameworks.Trim()}). Pick one with --property TargetFramework=<tfm>.");
        }

        if (exitCode != 0 || targetPath is null || !File.Exists(targetPath))
        {
            throw new InvalidOperationException($"Building {Path.GetFileName(testProjectPath)} failed (exit code {exitCode}):{Environment.NewLine}{output.Trim()}");
        }

        return targetPath;
    }

    /// <summary>The full paths of the projects a project file references, or none when it cannot be read.</summary>
    public static IReadOnlyList<string> References(string projectPath)
    {
        try
        {
            XDocument document = XDocument.Load(projectPath);
            string directory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
            return [.. document.Descendants()
                .Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => e.Attribute("Include")?.Value)
                .OfType<string>()
                .Select(include => Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar))))];
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// True when a project file looks like a test project: IsTestProject is set, or it references a test SDK or framework
    /// package. Stryker.NET is run from the test project's folder, so this tells mutate.net it was started there too.
    /// </summary>
    public static bool IsTestProject(string projectPath)
    {
        try
        {
            XDocument document = XDocument.Load(projectPath);
            return document.Descendants().Any(e =>
                (e.Name.LocalName == "IsTestProject" && string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                || (e.Name.LocalName == "PackageReference" && e.Attribute("Include")?.Value is { } package && IsTestPackage(package)))
                || document.Root?.Attribute("Sdk")?.Value is { } sdk && sdk.StartsWith("MSTest.Sdk", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when a project in a solution should be treated as a test project and not mutated: it looks like one to
    /// <see cref="IsTestProject"/>, says it is a Microsoft.Testing.Platform application, or its name ends in
    /// <c>.Tests</c> or <c>.Test</c> (which also catches IsTestProject set in a Directory.Build.props).
    /// </summary>
    public static bool LooksLikeTestProject(string projectPath)
    {
        string name = Path.GetFileNameWithoutExtension(projectPath);
        if (name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".Test", StringComparison.OrdinalIgnoreCase) || IsTestProject(projectPath))
        {
            return true;
        }

        try
        {
            XDocument document = XDocument.Load(projectPath);
            return document.Descendants().Any(e =>
                e.Name.LocalName is "IsTestingPlatformApplication" or "EnableMSTestRunner" or "UseMicrosoftTestingPlatformRunner" or "EnableNUnitRunner" or "TestingPlatformDotnetTestSupport"
                && string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// <see cref="LooksLikeTestProject"/>, or a name such as <c>ShopUnitTests</c>, which alone is too weak a sign to
    /// leave a project of a solution unmutated.
    /// </summary>
    private static bool HoldsTests(string projectPath) =>
        Path.GetFileNameWithoutExtension(projectPath).EndsWith("Tests", StringComparison.Ordinal) || LooksLikeTestProject(projectPath);

    /// <summary>The projects a project references, directly or through other references, as full paths.</summary>
    public static IReadOnlySet<string> ReferenceClosure(string projectPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(References(projectPath));
        while (pending.TryPop(out string? next))
        {
            if (seen.Add(next) && File.Exists(next))
            {
                foreach (string reference in References(next))
                {
                    pending.Push(reference);
                }
            }
        }

        return seen;
    }

    /// <summary>
    /// Builds a whole solution once (MSBuild builds its projects in parallel and each shared project only once).
    /// Returns the exit code and the build output.
    /// </summary>
    public static async Task<(int ExitCode, string Output)> BuildSolutionAsync(string solutionPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken, Action<string>? log = null)
    {
        var args = new List<string> { "build", solutionPath, "-nologo", "-v:q" };
        args.AddRange(properties.Select(p => $"-p:{p.Key}={p.Value}"));
        log?.Invoke("dotnet " + string.Join(' ', args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a)));
        (int exitCode, string output) = await RunAsync("dotnet", args, cancellationToken).ConfigureAwait(false);
        if (log is not null)
        {
            foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                log("  " + line);
            }
        }

        return (exitCode, output);
    }

    /// <summary>
    /// The output assembly (<c>TargetPath</c>) of a project that is already built, read by evaluating the project
    /// without building it, so several can be read at once. Null when it is not there (not built, or several
    /// target frameworks and none chosen).
    /// </summary>
    public static async Task<string?> BuiltTargetPathAsync(string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var args = new List<string> { "msbuild", projectPath, "-nologo", "-getProperty:TargetPath" };
        args.AddRange(properties.Select(p => $"-p:{p.Key}={p.Value}"));
        (int exitCode, string output) = await RunAsync("dotnet", args, cancellationToken).ConfigureAwait(false);
        string? targetPath = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || l.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        return exitCode == 0 && targetPath is not null && File.Exists(targetPath) ? targetPath : null;
    }

    private static readonly string[] s_testPackages = ["Microsoft.NET.Test.Sdk", "xunit", "MSTest", "NUnit", "TUnit", "Microsoft.Testing.Platform"];

    /// <summary>The Microsoft.Testing.Platform client drives test hosts from outside, so a project that uses it holds no tests.</summary>
    private const string TestingPlatformClient = "Microsoft.Testing.Platform.ServerMode.Client";

    private static bool IsTestPackage(string package) =>
        s_testPackages.Any(t => package.StartsWith(t, StringComparison.OrdinalIgnoreCase))
        && !package.StartsWith(TestingPlatformClient, StringComparison.OrdinalIgnoreCase);

    private static bool References(string candidate, string project)
    {
        try
        {
            XDocument document = XDocument.Load(candidate);
            string directory = Path.GetDirectoryName(candidate)!;
            return document.Descendants()
                .Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => e.Attribute("Include")?.Value)
                .OfType<string>()
                .Any(include => string.Equals(
                    Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar))),
                    project,
                    StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Enumerate(string directory, int depth)
    {
        IEnumerable<string> files;
        IEnumerable<string> directories;
        try
        {
            files = [.. Directory.EnumerateFiles(directory, "*.csproj"), .. Directory.EnumerateFiles(directory, "*.fsproj")];
            directories = depth > 0 ? Directory.EnumerateDirectories(directory) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string file in files)
        {
            yield return file;
        }

        foreach (string child in directories)
        {
            if (!s_skippedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                foreach (string file in Enumerate(child, depth - 1))
                {
                    yield return file;
                }
            }
        }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string file, IEnumerable<string> args, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {file}.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var output = new StringBuilder(await stdout.ConfigureAwait(false));
        output.Append(await stderr.ConfigureAwait(false));
        return (process.ExitCode, output.ToString());
    }
}
