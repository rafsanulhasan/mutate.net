using System.Text.Json;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Php;

/// <summary>
/// Measures the code coverage of a PHP project with PHPUnit's own coverage: one run of the tests on a copy of the original
/// code. PHP counts nothing itself, so it needs Xdebug, which also tells branches, or PCOV, which tells lines and methods.
/// </summary>
public static class PhpCodeCoverage
{
    /// <summary>What to do when PHP cannot count.</summary>
    internal const string NoDriver = "PHP counts no lines itself: install the PCOV extension (lines and methods) or Xdebug (branches too) to have these figures.";

    /// <summary>Why branches are missing with PCOV.</summary>
    internal const string NoBranches = "PCOV does not tell branches; Xdebug does.";

    /// <summary>Runs the tests and reads what they covered.</summary>
    /// <param name="engine">The engine and PHP.</param>
    /// <param name="project">The composer.json, or its folder.</param>
    /// <param name="filter">The files to report.</param>
    /// <param name="testFilter">The tests to run; null for all.</param>
    /// <param name="work">A folder for the copy.</param>
    /// <param name="cancellationToken">Stops the tests.</param>
    public static async Task<CodeCoverage> MeasureAsync(PhpEngine engine, string project, MutationFilter filter, TestFilter? testFilter, string work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(filter);
        string manifest = Path.GetFullPath(PhpLanguageModule.IsProject(project) ? project : Path.Combine(project, PhpLanguageModule.ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        ProcessResult asked = await ProcessRunner.RunAsync(
            engine.PhpPath, ["-r", "echo extension_loaded('xdebug') && version_compare(phpversion('xdebug'), '3.0', '>=') ? 'xdebug' : (extension_loaded('pcov') ? 'pcov' : '');"], root, null, null, cancellationToken).ConfigureAwait(false);
        string driver = asked.Output.Trim();
        if (driver is not ("xdebug" or "pcov"))
        {
            return CodeCoverage.NotMeasured(NoDriver);
        }

        var composer = ComposerProject.Read(await File.ReadAllTextAsync(manifest, cancellationToken).ConfigureAwait(false));
        IReadOnlyList<string> sources = composer.Sources(root);
        Task<IReadOnlyList<string>> files = engine.Core.FilesAsync("php", root, sources, filter, cancellationToken);
        string copy = Path.Combine(work, "src");
        string runtime = Path.Combine(work, "runtime");
        TreeBuild.Copy(root, copy, Path.GetFullPath(work), PhpLanguageModule.NotCopied);
        await PhpLanguageModule.WriteRuntimeAsync(runtime, cancellationToken).ConfigureAwait(false);
        string script = Path.Combine(runtime, "mutate_phpunit.php");
        Dictionary<string, string?> environment = PhpEngine.ProcessEnvironment(runtime);
        environment["MUTATE_AUTOLOAD"] = composer.VendorDirectory + "/autoload.php";
        string[]? tests = null;
        if (testFilter is not null)
        {
            // PHPUnit's own filter knows no groups together with names, so the tests are asked for first.
            string list = Path.Combine(work, "tests.json");
            string hits = Path.Combine(work, "hits");
            Directory.CreateDirectory(hits);
            ProcessResult listed = await RunAsync([], "coverage", list).ConfigureAwait(false);
            using JsonDocument all = JsonDocument.Parse(await ReadAsync(list, listed).ConfigureAwait(false));
            tests = [.. PhpTestRunner.Properties(all.RootElement.GetProperty("tests")).Where(t => testFilter.Matches(PhpTestRunner.InfoOf(t))).Select(t => t.Name)];
        }

        string request = Path.Combine(work, "request.json");
        string result = Path.Combine(work, "coverage.json");
        await File.WriteAllTextAsync(request, JsonSerializer.Serialize(new { tests, sources, branches = driver == "xdebug" }), cancellationToken).ConfigureAwait(false);
        environment["XDEBUG_MODE"] = "coverage";
        ProcessResult run = await RunAsync(driver == "pcov" ? ["-d", "pcov.enabled=1", "-d", "pcov.directory=" + copy] : ["-d", "pcov.enabled=0"], "measure", request, result).ConfigureAwait(false);
        var coverage = CodeCoverage.Parse(await ReadAsync(result, run).ConfigureAwait(false), (await files.ConfigureAwait(false)).ToHashSet());
        if (driver == "pcov")
        {
            coverage.AddNote(NoBranches);
        }

        return coverage;

        Task<ProcessResult> RunAsync(string[] options, params string[] arguments) => ProcessRunner.RunAsync(
            engine.PhpPath,
            [.. options, script, .. arguments],
            copy,
            environment,
            null,
            cancellationToken);
        async Task<string> ReadAsync(string file, ProcessResult from) => File.Exists(file)
            ? await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)
            : throw new InvalidOperationException($"PHPUnit gave no coverage (exit code {from.ExitCode}): {TreeBuild.Tail(from.Output + from.Error)}");
    }
}
