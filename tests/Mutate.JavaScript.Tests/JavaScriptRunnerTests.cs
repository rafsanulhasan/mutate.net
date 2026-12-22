using MutateNet.Core;

namespace MutateNet.JavaScript.Tests;

/// <summary>End to end on samples/js-calculator, whose tests run on Vitest, with the Rust engine.</summary>
public sealed class VitestRunnerTests() : JavaScriptRunnerTests("js-calculator", "vitest", NodeEngine.Rust);

/// <summary>End to end on samples/jest-calculator: the same code and tests, on Jest with ts-jest.</summary>
public sealed class JestRunnerTests() : JavaScriptRunnerTests("jest-calculator", "jest", NodeEngine.Rust);

/// <summary>Vitest with the Babel engine, the fallback where the Rust engine is not built.</summary>
public sealed class VitestBabelRunnerTests() : JavaScriptRunnerTests("js-calculator", "vitest", NodeEngine.Babel);

/// <summary>Jest with the Babel engine.</summary>
public sealed class JestBabelRunnerTests() : JavaScriptRunnerTests("jest-calculator", "jest", NodeEngine.Babel);

/// <summary>
/// End to end on a sample: the mutate-js engine finds the mutants and warm test processes run the sample's real
/// tests against them. Both samples hold the same code and tests, so the outcomes must match. Skipped when Node.js
/// or the sample's npm packages are missing.
/// </summary>
public abstract class JavaScriptRunnerTests(string sampleName, string framework, string analysis)
{
    private readonly string _sample = Path.Combine(FindRepositoryRoot(), "samples", sampleName);

    private async Task<(JavaScriptLanguageModule Module, MutationBuildResult Result)> AnalyzeSampleAsync(MutationFilter? filter = null, string? checker = null)
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(_sample, "node_modules", framework)), $"Run 'npm ci' in samples/{sampleName} first.");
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
            new MutationBuildRequest(Path.Combine(_sample, "package.json"), Path.Combine(_sample, ".mutate"), filter ?? MutationFilter.All),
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

    private static string TestId(CoverageResult coverage, string name) =>
        coverage.Tests.Single(t => t.DisplayName.EndsWith(name, StringComparison.Ordinal)).TestId;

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
        Assert.SkipUnless(Directory.Exists(Path.Combine(_sample, "node_modules", "typescript")), $"Run 'npm ci' in samples/{sampleName} first.");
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

        Assert.Equal(framework, runner.Runner);
        Assert.Equal(7, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        TestCoverage adds = coverage.Tests.Single(t => t.DisplayName.EndsWith("adds", StringComparison.Ordinal));
        Assert.StartsWith("test/calc.test.ts > calc", adds.DisplayName, StringComparison.Ordinal);
        // add() on lines 1 to 3: its body and its sum.
        Assert.Equal(result.Mutants.Where(m => m.Location.StartLine is >= 1 and <= 3).Select(m => m.Id), adds.CoveredMutantIds);
        Assert.NotNull(adds.Fingerprint);
        Assert.Equal(Path.Combine(_sample, "test", "calc.test.ts"), adds.SourceFile, ignoreCase: OperatingSystem.IsWindows());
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
        MutantRunResult limit = await runner.RunMutantAsync(MutantOn(result, "2 * 50", "2 / 50").Id, all, TimeSpan.FromSeconds(30), token);

        Assert.Equal((MutantStatus.Killed, TestId(coverage, "adds")), (plus.Status, plus.KillingTestId));
        Assert.Equal(MutantStatus.Survived, lessOrEqual.Status);
        Assert.Equal((MutantStatus.Killed, TestId(coverage, "has a limit of one hundred")), (limit.Status, limit.KillingTestId));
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
            coverage.Tests.Single(t => t.DisplayName.EndsWith("adds", StringComparison.Ordinal)).CoveredMutantIds);
        Assert.Equal(
            filtered.Mutants.Where(m => m.Location.StartLine == 23 || (m.Location.StartLine == 24 && m.MutatorId != "string.to-empty") || m.Location.StartLine == 25).Select(m => m.Id).Order(),
            coverage.Tests.Single(t => t.DisplayName.EndsWith("describes zero", StringComparison.Ordinal)).CoveredMutantIds.Order());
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

        Assert.Equal(MutantStatus.Timeout, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        Assert.Equal(MutantStatus.Killed, after.Status);
        Assert.Equal(1, runner.ProcessesStarted);
    }

    private static string FindRepositoryRoot()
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
