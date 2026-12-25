using System.Diagnostics;
using System.Xml.Linq;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>Finds and builds the test projects for a project under test.</summary>
public static class TestProjects
{
    private const string Dotnet = "dotnet";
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
            if (!string.Equals(candidate, project, StringComparison.OrdinalIgnoreCase) && References(candidate).Contains(project, StringComparer.OrdinalIgnoreCase))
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
    /// Of several target frameworks, the one that the TargetFramework property names is built when the project has it,
    /// or else the best that this machine can run (<see cref="TargetFrameworks.Runnable"/>).
    /// </summary>
    public static Task<string> BuildAsync(string testProjectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken, Action<string>? log = null) =>
        BuildAsync(Dotnet, testProjectPath, properties, log, cancellationToken);

    internal static async Task<string> BuildAsync(string dotnet, string testProjectPath, IReadOnlyDictionary<string, string> properties, Action<string>? log, CancellationToken cancellationToken)
    {
        string? framework = TargetFrameworks.MayBeSeveral(testProjectPath)
            ? await ChooseFrameworkAsync(dotnet, testProjectPath, properties, OperatingSystem.IsWindows(), cancellationToken).ConfigureAwait(false)
            : null;
        (int exitCode, string output) = await BuildForAsync(framework).ConfigureAwait(false);
        string? targetPath = TargetPath(output);
        if (exitCode == 0 && targetPath is null && framework is null)
        {
            // Another imported file names several frameworks, and a project with several has no single output.
            framework = await ChooseFrameworkAsync(dotnet, testProjectPath, properties, OperatingSystem.IsWindows(), cancellationToken).ConfigureAwait(false);
            if (framework is not null)
            {
                (exitCode, output) = await BuildForAsync(framework).ConfigureAwait(false);
                targetPath = TargetPath(output);
            }
        }

        if (exitCode != 0 || targetPath is null || !File.Exists(targetPath))
        {
            throw new InvalidOperationException($"Building {Path.GetFileName(testProjectPath)} failed (exit code {exitCode}):{Environment.NewLine}{output.Trim()}{Hint(output)}");
        }

        if (WasmTestApplication.Is(targetPath))
        {
            await PublishWasmAsync(dotnet, testProjectPath, targetPath, framework, properties, log, cancellationToken).ConfigureAwait(false);
        }
        else if (TargetFramework.OfAssembly(targetPath) is { } built && !TargetFrameworks.CanRun(built, OperatingSystem.IsWindows()))
        {
            throw new InvalidOperationException(CannotRun(testProjectPath, [built.ToString()]));
        }

        return targetPath;

        // -getProperty alone only evaluates the project; -t:Build makes it build and then report the path. The framework is
        // not passed as a property, which would also reach the restore of the projects it references.
        Task<(int ExitCode, string Output)> BuildForAsync(string? chosen) => RunAsync(
            dotnet,
            [
                "build", testProjectPath, "-nologo", "-v:q", "-t:Build", "-getProperty:TargetPath",
                .. chosen is null ? (string[])[] : ["-f", chosen],
                .. PropertyArguments(properties, withFramework: false),
            ],
            log,
            cancellationToken);
    }

    /// <summary>The framework to build a test project for, or null when it has only one.</summary>
    internal static async Task<string?> ChooseFrameworkAsync(string dotnet, string testProjectPath, IReadOnlyDictionary<string, string> properties, bool windows, CancellationToken cancellationToken)
    {
        (IReadOnlyList<string> frameworks, _) = await TargetFrameworks.ReadAsync(dotnet, testProjectPath, properties, cancellationToken).ConfigureAwait(false);
        if (frameworks.Count < 2)
        {
            return null;
        }

        IReadOnlyList<string> runnable = TargetFrameworks.Runnable(frameworks, await TargetFrameworks.RuntimesAsync(dotnet, cancellationToken).ConfigureAwait(false), windows);
        return runnable.Count > 0
            ? TargetFrameworks.Find(runnable, properties.FirstOrDefault(p => TargetFrameworks.IsProperty(p.Key)).Value) ?? runnable[0]
            : throw new InvalidOperationException(CannotRun(testProjectPath, frameworks));
    }

    /// <summary>The target frameworks of a test project, and which of them this machine can run.</summary>
    public static async Task<TestProjectFrameworks> FrameworksAsync(string testProjectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        (IReadOnlyList<string> all, _) = await TargetFrameworks.ReadAsync(Dotnet, testProjectPath, properties, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<Version> runtimes = await TargetFrameworks.RuntimesAsync(Dotnet, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> runnable = TargetFrameworks.Runnable(all, runtimes, OperatingSystem.IsWindows());
        return new TestProjectFrameworks(all, runnable, [.. runnable.Where(f => TargetFramework.TryParse(f, out TargetFramework? framework) && TargetFrameworks.Installed(framework, runtimes))]);
    }

    private static async Task PublishWasmAsync(string dotnet, string testProjectPath, string targetPath, string? framework, IReadOnlyDictionary<string, string> properties, Action<string>? log, CancellationToken cancellationToken)
    {
        string name = Path.GetFileName(testProjectPath);
        if (await WasmTestApplication.NodeProblemAsync(WasmTestApplication.Node(Environment.GetEnvironmentVariable), cancellationToken).ConfigureAwait(false) is { } problem)
        {
            throw new InvalidOperationException($"{name} is compiled to WebAssembly, and mutate.net runs such tests with Node.js: {problem} Install Node.js, or set {WasmTestApplication.NodeVariable} to its path.");
        }

        (int exitCode, string output) = await RunAsync(
            dotnet, [.. WasmTestApplication.PublishArguments(testProjectPath, targetPath, framework, PropertyArguments(properties, withFramework: false))], log, cancellationToken).ConfigureAwait(false);
        if (exitCode != 0 || !File.Exists(WasmTestApplication.DotnetScript(targetPath)))
        {
            throw new InvalidOperationException($"Publishing {name} for WebAssembly failed (exit code {exitCode}):{Environment.NewLine}{output.Trim()}");
        }
    }

    private static string CannotRun(string testProjectPath, IReadOnlyList<string> frameworks) =>
        $"{Path.GetFileName(testProjectPath)} targets {string.Join(", ", frameworks)}, whose tests do not run as a program on this machine: "
        + "Android, iOS and Mac Catalyst tests need a device or an emulator, Windows ones Windows. "
        + "Add a framework without a platform, such as net11.0, to the project and to the projects it references (docs/platforms.md).";

    /// <summary>What to do about a test project that references an app built only for devices, as a new MAUI project is.</summary>
    private static string Hint(string output) =>
        output.Contains("NU1201", StringComparison.Ordinal)
            ? $"{Environment.NewLine}The test project's target framework is not among those of a project it references. For a MAUI or browser app, add the test project's framework, such as net11.0, to the app's TargetFrameworks (docs/platforms.md)."
            : "";

    private static IEnumerable<string> PropertyArguments(IReadOnlyDictionary<string, string> properties, bool withFramework = true) =>
        properties.Where(p => withFramework || !TargetFrameworks.IsProperty(p.Key)).Select(p => $"-p:{p.Key}={p.Value}");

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
    public static Task<(int ExitCode, string Output)> BuildSolutionAsync(string solutionPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken, Action<string>? log = null) =>
        BuildSolutionAsync(Dotnet, solutionPath, properties, log, cancellationToken);

    internal static async Task<(int ExitCode, string Output)> BuildSolutionAsync(string dotnet, string solutionPath, IReadOnlyDictionary<string, string> properties, Action<string>? log, CancellationToken cancellationToken)
    {
        var args = new List<string> { "build", solutionPath, "-nologo", "-v:q" };
        // Every project builds for its own frameworks: one for all would break the projects that lack it.
        args.AddRange(PropertyArguments(properties, withFramework: false));
        return await RunAsync(dotnet, args, log, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The output assembly (<c>TargetPath</c>) of a project that is already built, read by evaluating the project
    /// without building it, so several can be read at once. Null when it is not there (not built, or several
    /// target frameworks and none chosen).
    /// </summary>
    public static Task<string?> BuiltTargetPathAsync(string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken) =>
        BuiltTargetPathAsync(Dotnet, projectPath, properties, cancellationToken);

    internal static async Task<string?> BuiltTargetPathAsync(string dotnet, string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var args = new List<string> { "msbuild", projectPath, "-nologo", "-getProperty:TargetPath" };
        args.AddRange(PropertyArguments(properties));
        (int exitCode, string output) = await RunAsync(dotnet, args, null, cancellationToken).ConfigureAwait(false);
        string? targetPath = TargetPath(output);
        // A WebAssembly test application also has to be published, which a build of its own does.
        return exitCode == 0 && targetPath is not null && File.Exists(targetPath) && !WasmTestApplication.Is(targetPath) ? targetPath : null;
    }

    /// <summary>
    /// The .runsettings files that a test project names for its own runs, read by evaluating the project without building
    /// it. None when it cannot be evaluated.
    /// </summary>
    public static Task<ProjectRunSettings> RunSettingsAsync(string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken) =>
        RunSettingsAsync(Dotnet, projectPath, properties, cancellationToken);

    internal static async Task<ProjectRunSettings> RunSettingsAsync(string dotnet, string projectPath, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var args = new List<string> { "msbuild", projectPath, "-nologo", "-getProperty:VSTestSetting,RunSettingsFilePath,TestingPlatformCommandLineArguments" };
        args.AddRange(properties.Select(p => $"-p:{p.Key}={p.Value}"));
        (int exitCode, string output) = await RunAsync(dotnet, args, null, cancellationToken).ConfigureAwait(false);
        return exitCode == 0 ? RunSettings.FromProperties(output, projectPath) : ProjectRunSettings.None;
    }

    private static readonly string[] s_testPackages = ["Microsoft.NET.Test.Sdk", "xunit", "MSTest", "NUnit", "TUnit", "Microsoft.Testing.Platform"];

    /// <summary>The Microsoft.Testing.Platform client drives test hosts from outside, so a project that uses it holds no tests.</summary>
    private const string TestingPlatformClient = "Microsoft.Testing.Platform.ServerMode.Client";

    private static bool IsTestPackage(string package) =>
        s_testPackages.Any(t => package.StartsWith(t, StringComparison.OrdinalIgnoreCase))
        && !package.StartsWith(TestingPlatformClient, StringComparison.OrdinalIgnoreCase);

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

    /// <summary>The path that <c>-getProperty:TargetPath</c> prints, after what else the build says.</summary>
    private static string? TargetPath(string output) =>
        Lines(output).LastOrDefault(l => l.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || l.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    private static string[] Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>What dotnet finds in its environment besides what this process has.</summary>
    internal static void SetEnvironment(IDictionary<string, string?> environment)
    {
        environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        environment["DOTNET_NOLOGO"] = "1";
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string dotnet, List<string> args, Action<string>? log, CancellationToken cancellationToken)
    {
        log?.Invoke("dotnet " + string.Join(' ', args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a)));
        var info = new ProcessStartInfo(dotnet, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        SetEnvironment(info.Environment);
        // Only a file that the shell opens can start without a process of its own.
        using Process process = Process.Start(info)!;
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

        string output = await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false);
        foreach (string line in log is null ? [] : Lines(output))
        {
            log!("  " + line);
        }

        return (process.ExitCode, output);
    }
}

/// <summary>The target frameworks of a test project.</summary>
/// <param name="All">Every one.</param>
/// <param name="Runnable">Those whose tests this system can run, best first.</param>
/// <param name="Installed">Those of them whose runtime is there.</param>
public sealed record TestProjectFrameworks(IReadOnlyList<string> All, IReadOnlyList<string> Runnable, IReadOnlyList<string> Installed);
