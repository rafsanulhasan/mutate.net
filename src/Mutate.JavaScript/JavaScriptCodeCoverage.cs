using MutateNet.Core;

namespace MutateNet.JavaScript;

/// <summary>
/// Measures the code coverage of a JavaScript or TypeScript project with counters that the mutate-js engine puts into its files,
/// as Istanbul does: one run of all tests, with the project's own test runner, without mutants.
/// </summary>
public static class JavaScriptCodeCoverage
{
    /// <summary>Runs the tests and reads what they covered.</summary>
    /// <param name="options">How the tests run.</param>
    /// <param name="work">A folder for the result.</param>
    /// <param name="cancellationToken">Stops the tests.</param>
    public static async Task<CodeCoverage> MeasureAsync(JavaScriptTestRunnerOptions options, string work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        Directory.CreateDirectory(work);
        string file = Path.Combine(work, "coverage.json");
        NodeEngine engine = options.Engine;
        ProcessResult run = await ProcessRunner.RunAsync(
            engine.NodePath,
            [engine.ScriptPath, "coverage", .. NodeEngine.FilterArguments(options.ProjectDirectory, options.Filter with { ExcludeMutators = [] }), "--out", file, .. options.RunnerArguments()],
            options.ProjectDirectory,
            new Dictionary<string, string?> { ["NO_COLOR"] = "1", ["FORCE_COLOR"] = "0" },
            null,
            cancellationToken).ConfigureAwait(false);
        return File.Exists(file)
            ? CodeCoverage.Parse(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false))
            : throw new InvalidOperationException($"the test runner gave no coverage (exit code {run.ExitCode}): {run.Error.Trim()}");
    }
}
