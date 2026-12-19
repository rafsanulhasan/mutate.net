using MutateNet.Core;

namespace MutateNet.JavaScript.Tests;

/// <summary>
/// End to end on samples/js-calculator: the mutate-js engine finds the mutants and warm Vitest processes run the
/// sample's real tests against them. Skipped when Node.js or the sample's npm packages are missing.
/// </summary>
public sealed class VitestTestRunnerTests
{
    private static readonly string s_sample = Path.Combine(FindRepositoryRoot(), "samples", "js-calculator");

    private static async Task<(JavaScriptLanguageModule Module, MutationBuildResult Result)> AnalyzeSampleAsync()
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(s_sample, "node_modules", "vitest")), "Run 'npm ci' in samples/js-calculator first.");
        NodeEngine engine;
        try
        {
            engine = NodeEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new JavaScriptLanguageModule(engine);
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(s_sample, "package.json"), Path.Combine(s_sample, ".mutate"), MutationFilter.All),
            TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        return (module, result);
    }

    private static VitestTestRunner NewRunner(JavaScriptLanguageModule module, MutationBuildResult result, int concurrency = 1) => new(new VitestTestRunnerOptions
    {
        Engine = module.Engine,
        ProjectDirectory = result.ArtifactPath!,
        ExpectedMutants = result.Mutants.Count,
        Concurrency = concurrency,
    });

    private static Mutant MutantOn(MutationBuildResult result, string original, string replacement) =>
        result.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement);

    [Fact]
    public async Task The_sample_is_analyzed_into_mutants_of_its_source_file_only()
    {
        (_, MutationBuildResult result) = await AnalyzeSampleAsync();

        Assert.Equal("js-calculator", result.ProjectName);
        Assert.Equal("javascript", result.Language);
        Assert.All(result.Mutants, m => Assert.Equal("src/calc.ts", m.FilePath));
        Assert.Equal(result.Mutants.Count, result.Mutants.Select(m => m.Key).Distinct().Count());
        Assert.Contains(result.Mutants, m => m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 2);
    }

    [Fact]
    public async Task The_coverage_pass_records_which_mutants_each_test_reaches()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using VitestTestRunner runner = NewRunner(module, result);

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(7, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        TestCoverage adds = coverage.Tests.Single(t => t.DisplayName == "test/calc.test.ts > calc > adds");
        Assert.Equal(result.Mutants.Where(m => m.Location.StartLine == 2).Select(m => m.Id), adds.CoveredMutantIds);
        Assert.NotNull(adds.Fingerprint);
        Assert.Equal(Path.Combine(s_sample, "test", "calc.test.ts"), adds.SourceFile, ignoreCase: OperatingSystem.IsWindows());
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
        await using VitestTestRunner runner = NewRunner(module, result);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        string Test(string name) => coverage.Tests.Single(t => t.DisplayName.EndsWith(name, StringComparison.Ordinal)).TestId;

        MutantRunResult plus = await runner.RunMutantAsync(MutantOn(result, "a + b", "a - b").Id, [Test("adds")], TimeSpan.FromSeconds(30), token);
        MutantRunResult lessOrEqual = await runner.RunMutantAsync(MutantOn(result, "value < min", "value <= min").Id, [Test("keeps values in range")], TimeSpan.FromSeconds(30), token);
        MutantRunResult limit = await runner.RunMutantAsync(MutantOn(result, "2 * 50", "2 / 50").Id, all, TimeSpan.FromSeconds(30), token);

        Assert.Equal((MutantStatus.Killed, Test("adds")), (plus.Status, plus.KillingTestId));
        Assert.Equal(MutantStatus.Survived, lessOrEqual.Status);
        Assert.Equal((MutantStatus.Killed, Test("has a limit of one hundred")), (limit.Status, limit.KillingTestId));
        Assert.Equal(1, runner.ProcessesStarted);
    }

    [Fact]
    public async Task An_endless_loop_times_out_and_a_new_process_takes_over()
    {
        (JavaScriptLanguageModule module, MutationBuildResult result) = await AnalyzeSampleAsync();
        await using VitestTestRunner runner = NewRunner(module, result);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        string sums = coverage.Tests.Single(t => t.DisplayName.EndsWith("sums", StringComparison.Ordinal)).TestId;
        string adds = coverage.Tests.Single(t => t.DisplayName.EndsWith("adds", StringComparison.Ordinal)).TestId;

        MutantRunResult loop = await runner.RunMutantAsync(MutantOn(result, "i++", "i--").Id, [sums], TimeSpan.FromSeconds(2), token);
        MutantRunResult after = await runner.RunMutantAsync(MutantOn(result, "a + b", "a - b").Id, [adds], TimeSpan.FromSeconds(30), token);

        Assert.Equal(MutantStatus.Timeout, loop.Status);
        Assert.Equal(MutantStatus.Killed, after.Status);
        Assert.Equal(2, runner.ProcessesStarted);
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
