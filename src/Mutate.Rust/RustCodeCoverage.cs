using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Rust;

/// <summary>
/// Measures the code coverage of a Rust package with the compiler's own counters (<c>-C instrument-coverage</c>), read by the
/// <c>llvm-tools</c> of its toolchain, as cargo-llvm-cov does: one run of all tests on a copy of the original code. Stable Rust
/// tells lines and functions, and no branches.
/// </summary>
public static class RustCodeCoverage
{
    /// <summary>What to do when the tools are not there.</summary>
    internal const string NoTools = "Rust's coverage tools are not installed: run 'rustup component add llvm-tools' to have these figures.";

    /// <summary>Why there are no branches.</summary>
    internal const string NoBranches = "Stable Rust does not count branches.";

    /// <summary>Runs the tests and reads what they covered.</summary>
    /// <param name="engine">The engine and cargo.</param>
    /// <param name="project">The package's Cargo.toml, or its folder.</param>
    /// <param name="filter">The files to report.</param>
    /// <param name="work">A folder for the copy.</param>
    /// <param name="target">The folder for cargo's output, kept for the next run.</param>
    /// <param name="cancellationToken">Stops the tests.</param>
    public static Task<CodeCoverage> MeasureAsync(RustEngine engine, string project, MutationFilter filter, string work, string target, CancellationToken cancellationToken) =>
        MeasureAsync(engine, project, filter, work, target, Environment.GetEnvironmentVariable, cancellationToken);

    /// <summary>The same with the given environment.</summary>
    internal static async Task<CodeCoverage> MeasureAsync(
        RustEngine engine, string project, MutationFilter filter, string work, string target, Func<string, string?> variable, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(filter);
        string manifest = Path.GetFullPath(RustLanguageModule.IsProject(project) ? project : Path.Combine(project, RustLanguageModule.ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        if (await ToolsAsync(engine, root, cancellationToken).ConfigureAwait(false) is not { } tools)
        {
            return CodeCoverage.NotMeasured(NoTools);
        }

        Dictionary<string, string?> environment = RustLanguageModule.CargoEnvironment(target, $"{variable("RUSTFLAGS")} -C instrument-coverage");
        // The counters need no debug information, and the build is faster without.
        environment["CARGO_PROFILE_DEV_DEBUG"] = "0";
        environment["CARGO_PROFILE_TEST_DEBUG"] = "0";
        ProcessResult metadata = await ProcessRunner.RunAsync(engine.CargoPath, ["metadata", "--no-deps", "--format-version", "1", "--manifest-path", manifest], root, environment, null, cancellationToken).ConfigureAwait(false);
        string workspace = CargoOutput.ParseMetadata(Succeeded(metadata, "cargo metadata"), manifest).WorkspaceRoot;
        string copy = Path.Combine(work, "src");
        RustLanguageModule.CopyWorkspace(workspace, copy, Path.GetFullPath(work));
        string package = Path.GetFullPath(Path.Combine(copy, Path.GetRelativePath(workspace, root)));

        // Build scripts and macros count too; that is of no interest.
        string[] tests = ["test", "--tests", "--manifest-path", Path.Combine(package, RustLanguageModule.ProjectFileName)];
        environment["LLVM_PROFILE_FILE"] = Path.Combine(work, "build", "%m.profraw");
        ProcessResult build = await ProcessRunner.RunAsync(engine.CargoPath, [.. tests, "--no-run", "--message-format=json"], package, environment, null, cancellationToken).ConfigureAwait(false);
        string[] programs = CargoOutput.Programs(Succeeded(build, "The build with coverage"));

        // Tests that fail do not matter.
        string counts = Path.Combine(work, "counts");
        environment["LLVM_PROFILE_FILE"] = Path.Combine(counts, "%p-%m.profraw");
        await ProcessRunner.RunAsync(engine.CargoPath, [.. tests, "--no-fail-fast"], package, environment, null, cancellationToken).ConfigureAwait(false);
        if (programs.Length == 0 || !Directory.Exists(counts))
        {
            return CodeCoverage.NotMeasured("No test of the package ran.");
        }

        LlvmCoverage.Export export = await LlvmCoverage.ExportAsync(tools, Directory.EnumerateFiles(counts), programs, branches: false, work, cancellationToken).ConfigureAwait(false);
        Dictionary<string, int[][]> files = JsonSerializer.Deserialize<Dictionary<string, int[][]>>(
            await engine.RunCoreAsync(["files", "--root", root, .. RustEngine.FilterArguments(filter with { ExcludeMutators = [] })], cancellationToken).ConfigureAwait(false))!;
        return Read(export, package, files);
    }

    /// <summary>Reads what llvm-cov wrote.</summary>
    /// <param name="export">Its output.</param>
    /// <param name="package">The folder the files are in.</param>
    /// <param name="files">The files to report, with the first and last lines of their tests.</param>
    internal static CodeCoverage Read(LlvmCoverage.Export export, string package, IReadOnlyDictionary<string, int[][]> files)
    {
        var coverage = new CodeCoverage { HasBranches = false };
        coverage.AddNote(NoBranches);
        LlvmCoverage.Read(
            export,
            path => Path.GetRelativePath(package, path).Replace('\\', '/') is { } file && files.ContainsKey(file) ? file : null,
            (file, line) => files[file].Any(t => t[0] <= line && line <= t[1]),
            coverage);
        return coverage;
    }

    /// <summary>The folder with the llvm-tools of the package's toolchain, or null.</summary>
    private static async Task<string?> ToolsAsync(RustEngine engine, string root, CancellationToken cancellationToken)
    {
        // rustc is next to cargo; run in the package's folder, both pick the toolchain it asks for.
        string beside = Path.Combine(Path.GetDirectoryName(engine.CargoPath)!, Platform.Executable("rustc", OperatingSystem.IsWindows()));
        ProcessResult asked = await ProcessRunner.RunAsync(File.Exists(beside) ? beside : "rustc", ["--print", "target-libdir"], root, null, null, cancellationToken).ConfigureAwait(false);
        string folder = asked.ExitCode == 0 ? asked.Output.Trim() : "";
        string? bin = folder.Length == 0 ? null : Path.Combine(Path.GetDirectoryName(folder)!, "bin");
        return bin is not null && File.Exists(LlvmCoverage.Tool(bin, "llvm-cov")) ? bin : null;
    }

    private static string Succeeded(ProcessResult result, string what) => result.ExitCode == 0
        ? result.Output
        : throw new InvalidOperationException($"{what} failed: {result.Error.Trim()}");
}
