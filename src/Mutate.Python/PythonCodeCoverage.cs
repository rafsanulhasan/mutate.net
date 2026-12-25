using MutateNet.Core;

namespace MutateNet.Python;

/// <summary>
/// Measures the code coverage of a Python project: one run of all its tests with pytest on a copy of the original code, watched
/// by a plugin that uses <c>sys.monitoring</c>. The lines and branches are those coverage.py reports.
/// </summary>
public static class PythonCodeCoverage
{
    /// <summary>Why an older Python has no figures.</summary>
    internal const string NoMonitoring = "Python 3.12 or later is needed to measure coverage.";

    private const string Plugin = "__mutate_coverage__";

    /// <summary>Runs the tests and reads what they covered.</summary>
    /// <param name="engine">The engine and Python.</param>
    /// <param name="project">The pyproject.toml or setup.py, or its folder.</param>
    /// <param name="filter">The files to report.</param>
    /// <param name="work">A folder for the copy.</param>
    /// <param name="cancellationToken">Stops the tests.</param>
    public static async Task<CodeCoverage> MeasureAsync(PythonEngine engine, string project, MutationFilter filter, string work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(filter);
        string root = Path.GetFullPath(PythonLanguageModule.IsProject(project) ? Path.GetDirectoryName(Path.GetFullPath(project))! : project);
        ProcessResult supported = await ProcessRunner.RunAsync(engine.PythonPath, ["-c", "import sys; sys.exit(not hasattr(sys, 'monitoring'))"], root, null, null, cancellationToken).ConfigureAwait(false);
        if (supported.ExitCode != 0)
        {
            return CodeCoverage.NotMeasured(NoMonitoring);
        }

        string copy = Path.Combine(work, "src");
        string runtime = Path.Combine(work, "runtime");
        string files = Path.Combine(work, "files.json");
        string result = Path.Combine(work, "result.json");
        PythonLanguageModule.Copy(root, copy, Path.GetFullPath(work));
        Directory.CreateDirectory(runtime);
        await File.WriteAllTextAsync(Path.Combine(runtime, Plugin + ".py"), PythonLanguageModule.Resource(Plugin + ".py"), cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(
            files, await engine.RunCoreAsync(["files", "--root", root, .. PythonEngine.FilterArguments(filter with { ExcludeMutators = [] })], root, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        Dictionary<string, string?> environment = PythonLanguageModule.Environment(copy, runtime);
        environment["MUTATE_ROOT"] = copy;
        environment["MUTATE_FILES"] = files;
        environment["MUTATE_RESULT"] = result;

        // Tests that fail do not matter.
        ProcessResult run = await ProcessRunner.RunAsync(
            engine.PythonPath, ["-m", "pytest", "-p", Plugin, "-p", "no:cacheprovider", "-q", "--no-header"], copy, environment, null, cancellationToken).ConfigureAwait(false);
        return File.Exists(result)
            ? CodeCoverage.Parse(await File.ReadAllTextAsync(result, cancellationToken).ConfigureAwait(false))
            : throw new InvalidOperationException($"pytest gave no figures (exit code {run.ExitCode}): {(run.Error + run.Output).Trim()}");
    }
}
