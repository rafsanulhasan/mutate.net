using MutateNet.Core;

namespace MutateNet.Go;

/// <summary>
/// Measures the code coverage of a Go module with <c>go test -cover</c>: one run of all its tests on a copy of the original
/// code. Go tells the statements that ran, so there are lines and functions, and no branches.
/// </summary>
public static class GoCodeCoverage
{
    /// <summary>Why there are no branches.</summary>
    internal const string NoBranches = "Go counts statements and no branches.";

    /// <summary>Runs the tests and reads what they covered.</summary>
    /// <param name="engine">The engine and go.</param>
    /// <param name="project">The go.mod, or its folder.</param>
    /// <param name="filter">The files to report.</param>
    /// <param name="work">A folder for the copy.</param>
    /// <param name="cancellationToken">Stops the tests.</param>
    public static async Task<CodeCoverage> MeasureAsync(GoEngine engine, string project, MutationFilter filter, string work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(filter);
        string manifest = Path.GetFullPath(GoLanguageModule.IsProject(project) ? project : Path.Combine(project, GoLanguageModule.ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        string copy = Path.Combine(work, "src");
        string profile = Path.Combine(work, "profile.txt");
        GoLanguageModule.Copy(root, copy, Path.GetFullPath(work));
        OutsidePaths.MakeAbsolute(Path.Combine(copy, GoLanguageModule.ProjectFileName), manifest, root, GoLanguageModule.ReplacementFolder());

        // Tests that fail do not matter: go writes the profile all the same.
        ProcessResult run = await ProcessRunner.RunAsync(
            engine.GoPath, ["test", "-vet=off", "-count=1", "-covermode=set", "-coverpkg=./...", $"-coverprofile={profile}", "./..."], copy, engine.ProcessEnvironment(), null, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(profile))
        {
            throw new InvalidOperationException($"go test -cover gave no figures: {(run.Error + run.Output).Trim()}");
        }

        var coverage = CodeCoverage.Parse(
            await engine.RunCoreAsync(["coverage", "--root", root, "--profile", profile, .. GoEngine.FilterArguments(filter with { ExcludeMutators = [] })], root, cancellationToken).ConfigureAwait(false));
        coverage.AddNote(NoBranches);
        return coverage;
    }
}
