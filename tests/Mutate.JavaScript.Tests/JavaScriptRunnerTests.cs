using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.JavaScript.Tests;

/// <summary>End to end on tests/fixtures/js-calculator, whose tests run on Vitest, with the Rust engine.</summary>
public sealed class VitestRunnerTests() : JavaScriptRunnerTests("js-calculator", "vitest", NodeEngine.Rust);

/// <summary>End to end on tests/fixtures/jest-calculator: the same code and tests, on Jest with ts-jest.</summary>
public sealed class JestRunnerTests() : JavaScriptRunnerTests("jest-calculator", "jest", NodeEngine.Rust);

/// <summary>Vitest with the Babel engine, the fallback where the Rust engine is not built.</summary>
public sealed class VitestBabelRunnerTests() : JavaScriptRunnerTests("js-calculator", "vitest", NodeEngine.Babel);

/// <summary>Jest with the Babel engine.</summary>
public sealed class JestBabelRunnerTests() : JavaScriptRunnerTests("jest-calculator", "jest", NodeEngine.Babel);

/// <summary>Mocha, with tsx and a .mocharc.json that asks for a Node.js option.</summary>
public sealed class MochaRunnerTests() : JavaScriptRunnerTests("mocha-calculator", "mocha", NodeEngine.Rust);

/// <summary>Jasmine, with tsx.</summary>
public sealed class JasmineRunnerTests() : JavaScriptRunnerTests("jasmine-calculator", "jasmine", NodeEngine.Rust);

/// <summary>Karma with Jasmine in headless Chrome, bundled by esbuild.</summary>
public sealed class KarmaRunnerTests() : JavaScriptRunnerTests("karma-calculator", "karma", NodeEngine.Rust)
{
    protected override string? TestFile => null;

    protected override bool CanRun => ChromePath() is not null;

    /// <summary>karma-chrome-launcher looks in the same places.</summary>
    private static string? ChromePath()
    {
        if (Environment.GetEnvironmentVariable("CHROME_BIN") is { Length: > 0 } configured)
        {
            return File.Exists(configured) ? configured : null;
        }

        string[] names = OperatingSystem.IsWindows()
            ? [.. new[] { "LOCALAPPDATA", "PROGRAMFILES", "PROGRAMFILES(X86)" }.Select(v => Path.Combine(Environment.GetEnvironmentVariable(v) ?? "", "Google", "Chrome", "Application", "chrome.exe"))]
            : OperatingSystem.IsMacOS()
                ? ["/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"]
                : [.. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').SelectMany(d => new[] { "google-chrome", "google-chrome-stable" }.Select(n => Path.Combine(d, n)))];
        return names.FirstOrDefault(File.Exists);
    }
}

/// <summary>Cucumber: the same seven tests as scenarios.</summary>
public sealed class CucumberRunnerTests() : JavaScriptRunnerTests("cucumber-calculator", "@cucumber/cucumber", NodeEngine.Rust)
{
    protected override string RunnerName => "cucumber";

    protected override string? TestFile => "features/calc.feature";

    protected override string TestSuffix(string name) => $"> {name} (line ";
}

/// <summary>
/// End to end on a sample: the mutate-js engine finds the mutants and warm test processes run the sample's real
/// tests against them. All samples hold the same code and tests, so the outcomes must match. Skipped when Node.js
/// or the sample's npm packages are missing.
/// </summary>
public abstract class JavaScriptRunnerTests(string sampleName, string framework, string analysis)
{
    /// <summary>The name the engine reports; the package's name unless they differ.</summary>
    protected virtual string RunnerName => framework;

    /// <summary>The file all tests are in, or null when the framework does not say.</summary>
    protected virtual string? TestFile => "test/calc.test.ts";

    /// <summary>False when something other than an npm package is missing.</summary>
    protected virtual bool CanRun => true;

    /// <summary>What a test's display name contains, given its name.</summary>
    protected virtual string TestSuffix(string name) => name;

    private readonly string _sample = Path.Combine(FindRepositoryRoot(), "tests", "fixtures", sampleName);

    private async Task<(JavaScriptLanguageModule Module, MutationBuildResult Result)> AnalyzeSampleAsync(MutationFilter? filter = null, string? checker = null, string? project = null)
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(_sample, "node_modules", framework)), $"Run 'npm ci' in tests/fixtures/{sampleName} first.");
        Assert.SkipUnless(CanRun, "No Chrome found. Install it or set CHROME_BIN.");
        NodeEngine engine;
        try
        {
            engine = NodeEngine.Locate(analysis);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new JavaScriptLanguageModule(engine) { Checker = checker };
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(project ?? _sample, "package.json"), Path.Combine(_sample, ".mutate"), filter ?? MutationFilter.All),
            TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        return (module, result);
    }

    private static JavaScriptTestRunner NewRunner(JavaScriptLanguageModule module, MutationBuildResult result, MutationFilter? filter = null) => new(new JavaScriptTestRunnerOptions
    {
        Engine = module.Engine,
        ProjectDirectory = result.ArtifactPath!,
        Filter = filter ?? MutationFilter.All,
        ExpectedMutants = result.Mutants.Count,
        Concurrency = 1,
    });

    private static Mutant MutantOn(MutationBuildResult result, string original, string replacement) =>
        result.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement);

    private TestCoverage Test(CoverageResult coverage, string name) =>
        coverage.Tests.Single(t => TestSuffix(name) is var text && (text == name ? t.DisplayName.EndsWith(text, StringComparison.Ordinal) : t.DisplayName.Contains(text, StringComparison.Ordinal)));

    private string TestId(CoverageResult coverage, string name) => Test(coverage, name).TestId;

    [Fact]
    public async Task The_sample_is_analyzed_into_mutants_of_its_source_file_only()
    {
        (_, MutationBuildResult result) = await AnalyzeSampleAsync();

        Assert.Equal(sampleName, result.ProjectName);
        Assert.Equal("javascript", result.Language);
        Assert.All(result.Mutants, m => Assert.Equal("src/calc.ts", m.FilePath));
        Assert.Equal(result.Mutants.Count, result.Mutants.Select(m => m.Key).Distinct().Count());
        Assert.Contains(result.Mutants, m => m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 2);
    }

    [Fact]
    public async Task The_typescript_checker_rejects_the_mutants_that_do_not_compile()
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(_sample, "node_modules", "typescript")), $"Run 'npm ci' in tests/fixtures/{sampleName} first.");
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync(checker: JavaScriptLanguageModule.TypeScriptChecker);

        // Emptying a function with a return type, and an arrow that must return a boolean or a number returning undefined.
        Mutant[] rejected = [.. result.Mutants.Where(m => m.Status == MutantStatus.CompileError)];
        Assert.Equal(7, rejected.Length);
        Assert.Equal(5, rejected.Count(m => m.MutatorId == "block.removal"));
        Assert.Equal(2, rejected.Count(m => m.MutatorId == "arrow.to-undefined"));
        Assert.StartsWith("TS2322: Type 'undefined' is not assignable to type 'boolean'.", MutantOn(result, "value % 2 === 0", "undefined").StatusReason, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Pending, MutantOn(result, "a + b", "a - b").Status);
        Assert.Equal(result.Mutants.Count - 7, result.Mutants.Count(m => m.Status == MutantStatus.Pending));

        TypeScriptCheck check = Assert.IsType<TypeScriptCheck>(module.LastCheck);
        Assert.Equal((result.Mutants.Count, 7, 0, 1), (check.Checked, check.Rejected, check.Skipped, check.Files));
        Assert.InRange(check.Checks, 2, result.Mutants.Count);
        Assert.Equal(["analyze", "typecheck"], result.Timings.Phases.Select(p => p.Key));
    }

    [Fact]
    public async Task Without_a_checker_every_mutant_is_tested()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();

        Assert.Null(module.LastCheck);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Equal(["analyze"], result.Timings.Phases.Select(p => p.Key));
    }

    [Fact]
    public async Task The_coverage_pass_records_which_mutants_each_test_reaches()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using JavaScriptTestRunner runner = NewRunner(module, result);

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RunnerName, runner.Runner);
        Assert.Equal(7, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        TestCoverage adds = Test(coverage, "adds");
        Assert.StartsWith(TestFile is null ? "calc" : TestFile + " > ", adds.DisplayName, StringComparison.Ordinal);
        // add() on lines 1 to 3: its body and its sum.
        Assert.Equal(result.Mutants.Where(m => m.Location.StartLine is >= 1 and <= 3).Select(m => m.Id), adds.CoveredMutantIds.Order());
        Assert.NotNull(adds.Fingerprint);
        Assert.Equal(TestFile is null ? null : Path.GetFullPath(Path.Combine(_sample, TestFile)), adds.SourceFile, ignoreCase: OperatingSystem.IsWindows());
        // LIMIT = 2 * 50 runs when the module is imported, before any test.
        Assert.Equal([MutantOn(result, "2 * 50", "2 / 50").Id], coverage.StaticMutantIds);
        // isEven and largest have no test.
        int[] covered = [.. coverage.Tests.SelectMany(t => t.CoveredMutantIds).Distinct()];
        Assert.DoesNotContain(MutantOn(result, "Math.max(...values)", "Math.min(...values)").Id, covered);
    }

    [Fact]
    public async Task Mutants_are_killed_or_survive_and_code_that_runs_on_import_sees_the_mutant()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using JavaScriptTestRunner runner = NewRunner(module, result);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];

        MutantRunResult plus = await runner.RunMutantAsync(MutantOn(result, "a + b", "a - b").Id, [TestId(coverage, "adds")], TimeSpan.FromSeconds(30), token);
        MutantRunResult lessOrEqual = await runner.RunMutantAsync(MutantOn(result, "value < min", "value <= min").Id, [TestId(coverage, "keeps values in range")], TimeSpan.FromSeconds(30), token);
        MutantRunResult limit = await runner.RunMutantAsync(MutantOn(result, "2 * 50", "2 / 50").Id, all, TimeSpan.FromSeconds(30), freshHost: true, token);
        MutantRunResult after = await runner.RunMutantAsync(MutantOn(result, "value < min", "value <= min").Id, all, TimeSpan.FromSeconds(30), token);

        Assert.Equal((MutantStatus.Killed, TestId(coverage, "adds")), (plus.Status, plus.KillingTestId));
        Assert.Equal(MutantStatus.Survived, lessOrEqual.Status);
        Assert.Equal((MutantStatus.Killed, TestId(coverage, "has a limit of one hundred")), (limit.Status, limit.KillingTestId));
        // The code loaded for the mutant before is gone again.
        Assert.Equal(MutantStatus.Survived, after.Status);
        Assert.Equal(1, runner.ProcessesStarted);
    }

    [Fact]
    public async Task Top_level_module_code_is_a_static_mutant_that_ignore_static_leaves_untested()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using JavaScriptTestRunner runner = NewRunner(module, result);
        CancellationToken token = TestContext.Current.CancellationToken;
        Mutant limit = MutantOn(result, "2 * 50", "2 / 50");
        Mutant plus = MutantOn(result, "a + b", "a - b");

        SchedulerResult ignoring = await MutantScheduler.RunAsync([limit, plus], runner, new SchedulerOptions { Concurrency = 1, IgnoreStatic = true }, null, token);

        Assert.True(limit.Static);
        Assert.False(plus.Static);
        Assert.Equal((MutantStatus.Ignored, "static mutant (--ignore-static)"), (limit.Status, limit.StatusReason));
        Assert.Equal(MutantStatus.Killed, plus.Status);
        Assert.Equal((1, 1), (ignoring.Tested, ignoring.StaticIgnored));

        limit.Status = MutantStatus.Pending;
        limit.StatusReason = null;
        SchedulerResult testing = await MutantScheduler.RunAsync([limit], runner, new SchedulerOptions { Concurrency = 1 }, null, token);

        Assert.Equal(MutantStatus.Killed, limit.Status);
        Assert.Equal(7, limit.CoveringTests);
        Assert.Equal(1, testing.StaticTested);
    }

    [Fact]
    public async Task A_run_with_another_filter_numbers_mutants_afresh_instead_of_reusing_cached_code()
    {
        // The first run instruments every mutator; the second leaves out arithmetic, which shifts every later id.
        (JavaScriptLanguageModule module, MutationBuildResult all) = await AnalyzeSampleAsync();
        await using (JavaScriptTestRunner first = NewRunner(module, all))
        {
            await first.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        }

        var filter = new MutationFilter { ExcludeMutators = ["arith.*"] };
        (_, MutationBuildResult filtered) = await AnalyzeSampleAsync(filter);
        await using JavaScriptTestRunner second = NewRunner(module, filtered, filter);

        CoverageResult coverage = await second.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        // Without its arithmetic mutant add() reaches only its body. describe(0) reaches its body (line 23), the
        // condition on line 24 (not its 'negative' string, which is not returned) and everything on line 25.
        Assert.Equal(
            filtered.Mutants.Where(m => m.Location.StartLine == 1).Select(m => m.Id),
            Test(coverage, "adds").CoveredMutantIds);
        Assert.Equal(
            filtered.Mutants.Where(m => m.Location.StartLine == 23 || (m.Location.StartLine == 24 && m.MutatorId != "string.to-empty") || m.Location.StartLine == 25).Select(m => m.Id).Order(),
            Test(coverage, "describes zero").CoveredMutantIds.Order());
    }

    [Fact]
    public async Task An_endless_loop_times_out_and_a_new_process_takes_over()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using JavaScriptTestRunner runner = NewRunner(module, result);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        MutantRunResult loop = await runner.RunMutantAsync(MutantOn(result, "i++", "i--").Id, [TestId(coverage, "sums")], TimeSpan.FromSeconds(3), token);
        MutantRunResult after = await runner.RunMutantAsync(MutantOn(result, "a + b", "a - b").Id, [TestId(coverage, "adds")], TimeSpan.FromSeconds(30), token);

        Assert.Equal(MutantStatus.Timeout, loop.Status);
        Assert.Equal(MutantStatus.Killed, after.Status);
        Assert.Equal(2, runner.ProcessesStarted);
    }

    [Fact]
    public async Task An_endless_loop_stops_at_its_hit_limit_and_the_process_stays_warm()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using JavaScriptTestRunner runner = NewRunner(module, result);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Mutant endless = MutantOn(result, "i++", "i--");
        TestCoverage sums = coverage.Tests.Single(t => t.TestId == TestId(coverage, "sums"));
        Assert.True(sums.HitCounts![sums.CoveredMutantIds.ToList().IndexOf(endless.Id)] > 0);

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, [sums.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);
        MutantRunResult after = await runner.RunMutantAsync(MutantOn(result, "a + b", "a - b").Id, [TestId(coverage, "adds")], TimeSpan.FromSeconds(30), token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        Assert.Equal(MutantStatus.Killed, after.Status);
        Assert.Equal(1, runner.ProcessesStarted);
    }

    [Fact]
    public async Task Nothing_is_left_behind_in_the_project()
    {
        // Most runners put an instrumented copy in .mutate/sandbox, where other test runs on the same sample put theirs
        // too, so this test has a project of its own. Its packages are found in the folders above it. Vitest and Jest
        // make no such copy, and would find the tests of a project inside the sample.
        bool shared = framework is "vitest" or "jest";
        string project = shared ? _sample : Path.Combine(_sample, ".mutate", "copy-" + Guid.NewGuid().ToString("n"));
        if (!shared)
        {
            Copy(_sample, project);
        }

        try
        {
            (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync(project: project);
            await using (JavaScriptTestRunner runner = NewRunner(module, result))
            {
                CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
                // A timeout kills the process before it can clean up.
                await runner.RunMutantAsync(MutantOn(result, "i++", "i--").Id, [TestId(coverage, "sums")], TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            }

            Assert.False(Directory.Exists(Path.Combine(project, ".mutate", "sandbox")));
        }
        finally
        {
            if (!shared)
            {
                TestFolder.Delete(project);
            }
        }
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string directory in Directory.GetDirectories(from).Where(d => Path.GetFileName(d) is not ("node_modules" or ".mutate")))
        {
            Copy(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }

    internal static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
