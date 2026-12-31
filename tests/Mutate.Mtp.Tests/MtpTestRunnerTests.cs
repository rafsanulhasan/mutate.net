using MutateNet.Core;

namespace MutateNet.Mtp.Tests;

/// <summary>End to end on tests/fixtures/Calculator: warm server-mode hosts run the real xUnit v3 tests against the mutated assembly.</summary>
public sealed class MtpTestRunnerTests(SampleFixture sample)
{
    private MtpTestRunner NewRunner(int concurrency = 1, string? filter = null, int? batchSize = null, Action<CoverageProgress>? progress = null) => new(new MtpTestRunnerOptions
    {
        TestApplicationPath = sample.TestApplication,
        MutatedAssemblyPath = sample.MutatedAssembly,
        MutantCount = sample.Mutants.Count,
        WorkingDirectory = sample.NewWorkingDirectory(),
        Concurrency = concurrency,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
        CoverageBatchSize = batchSize,
        CoverageProgress = progress,
    });

    private int MutantOn(int line, string replacement) =>
        sample.Mutants.First(m => m.Location.StartLine == line && m.ReplacementText.Contains(replacement, StringComparison.Ordinal)).Id;

    [Fact]
    public async Task Disposing_the_runner_deletes_its_sandbox()
    {
        string work = sample.NewWorkingDirectory();
        await using (var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = sample.TestApplication,
            MutatedAssemblyPath = sample.MutatedAssembly,
            MutantCount = sample.Mutants.Count,
            WorkingDirectory = work,
            Concurrency = 1,
        }))
        {
            await runner.WarmUpAsync(TestContext.Current.CancellationToken);
            Assert.True(Directory.Exists(Path.Combine(work, TestSandbox.DirectoryName)));
            Assert.True(runner.Sandbox!.Value.LinkedFiles > 0);
        }

        Assert.False(Directory.Exists(work));
        Assert.True(File.Exists(sample.TestApplication));
    }

    [Fact]
    public async Task The_coverage_pass_records_which_mutants_each_test_reaches()
    {
        await using MtpTestRunner runner = NewRunner();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(7, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        TestCoverage add = coverage.Tests.Single(t => t.DisplayName.EndsWith("Add_adds", StringComparison.Ordinal));
        Assert.Equal(sample.Mutants.Where(m => m.Location.StartLine == 5).Select(m => m.Id), add.CoveredMutantIds);
        // Nothing in Calc runs while the host starts or discovers tests.
        Assert.Empty(coverage.StaticMutantIds);
        // IsEven (line 17) and Largest (line 38) have no test.
        int[] covered = [.. coverage.Tests.SelectMany(t => t.CoveredMutantIds).Distinct()];
        Assert.All(sample.Mutants.Where(m => m.Location.StartLine is 17 or 38), m => Assert.DoesNotContain(m.Id, covered));
    }

    [Fact]
    public async Task A_mutant_the_tests_detect_is_killed_by_the_covering_test()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        int plusToMinus = MutantOn(5, "-");
        string[] covering = [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(plusToMinus)).Select(t => t.TestId)];

        MutantRunResult result = await runner.RunMutantAsync(plusToMinus, covering, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Killed, result.Status);
        Assert.Equal(covering.Single(), result.KillingTestId);
    }

    [Fact]
    public async Task A_mutant_the_tests_miss_survives_and_the_host_stays_warm()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        // value > max ? max : value with > changed to >= : Clamp(5, 0, 10) cannot tell them apart.
        int greaterToGreaterOrEqual = MutantOn(26, ">=");
        string[] covering = [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(greaterToGreaterOrEqual)).Select(t => t.TestId)];

        MutantRunResult survived = await runner.RunMutantAsync(greaterToGreaterOrEqual, covering, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        MutantRunResult killed = await runner.RunMutantAsync(MutantOn(5, "-"), [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Survived, survived.Status);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Fact]
    public async Task A_run_past_its_time_limit_is_a_timeout_and_the_host_is_replaced()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];

        MutantRunResult timedOut = await runner.RunMutantAsync(MutantOn(5, "-"), all, TimeSpan.FromMilliseconds(1), TestContext.Current.CancellationToken);
        MutantRunResult next = await runner.RunMutantAsync(MutantOn(14, "*"), all, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Timeout, timedOut.Status);
        Assert.Equal(MutantStatus.Killed, next.Status);
        Assert.Equal(2, runner.HostsStarted);
    }

    [Fact]
    public async Task An_endless_loop_stops_at_its_hit_limit_and_the_host_stays_warm()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        Mutant endless = sample.Mutants.First(m => m.OriginalText == "i < exponent" && m.ReplacementText == "true");
        TestCoverage power = coverage.Tests.Single(t => t.DisplayName.EndsWith("Power_multiplies", StringComparison.Ordinal));
        // Power(2, 10) checks the loop condition 11 times.
        Assert.Equal(11, power.HitCounts![power.CoveredMutantIds.ToList().IndexOf(endless.Id)]);

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1100, TestContext.Current.CancellationToken);
        MutantRunResult next = await runner.RunMutantAsync(MutantOn(5, "-"), [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        Assert.Equal(MutantStatus.Killed, next.Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Fact]
    public async Task A_mutant_in_static_initialization_is_only_seen_by_a_fresh_host()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        Mutant limit = sample.Mutants.Single(m => m.FilePath.EndsWith("Defaults.cs", StringComparison.Ordinal) && m.OriginalText == "2 * 50");
        Assert.True(limit.RunsOncePerProcess);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];

        // The warm host initialized Defaults during the coverage pass, so it never sees this mutant.
        MutantRunResult warm = await runner.RunMutantAsync(limit.Id, all, TimeSpan.FromSeconds(30), freshHost: false, TestContext.Current.CancellationToken);
        MutantRunResult fresh = await runner.RunMutantAsync(limit.Id, all, TimeSpan.FromSeconds(30), freshHost: true, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Survived, warm.Status);
        Assert.Equal(MutantStatus.Killed, fresh.Status);
        Assert.EndsWith("Limit_is_one_hundred", coverage.Tests.Single(t => t.TestId == fresh.KillingTestId).DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Discovery_reads_the_names_and_traits_a_filter_needs()
    {
        await using MtpTestRunner runner = NewRunner();
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        DiscoveredTest add = runner.Tests.Values.Single(t => t.DisplayName.EndsWith("Add_adds", StringComparison.Ordinal));
        Assert.Equal("Calculator.Tests.CalcTests", add.ClassName);
        Assert.Equal("Add_adds", add.MethodName);
        Assert.Equal("Calculator.Tests.CalcTests.Add_adds", add.FullyQualifiedName);
        DiscoveredTest power = runner.Tests.Values.Single(t => t.MethodName == "Power_multiplies");
        Assert.Contains(new KeyValuePair<string, string>("Category", "Slow"), power.Traits ?? []);
    }

    [Fact]
    public async Task A_test_filter_runs_only_the_selected_tests_for_coverage_and_for_mutants()
    {
        var reports = new List<CoverageProgress>();
        await using MtpTestRunner runner = NewRunner(filter: "FullyQualifiedName~Divide|Category=Slow", progress: reports.Add);

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Divide_by_zero_throws", "Divide_divides", "Power_multiplies"], coverage.Tests.Select(t => t.DisplayName.Split('.')[^1]).Order(StringComparer.Ordinal));
        Assert.Equal(7, coverage.Discovered);
        Assert.Equal(3, runner.CoverageRequests);
        Assert.Equal((0, 3, 7), (reports[0].Done, reports[0].Total, reports[0].Discovered));
        Assert.Equal(3, reports[^1].Done);
        // Add (line 5) is reached by no selected test, so the scheduler leaves it without coverage.
        Assert.DoesNotContain(coverage.Tests.SelectMany(t => t.CoveredMutantIds), id => id == MutantOn(5, "-"));

        // A mutant run gets the uids of selected tests only; asked for every test, the host runs just those.
        int divide = MutantOn(9, "!=");
        MutantRunResult killed = await runner.RunMutantAsync(divide, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Contains(coverage.Tests, t => t.TestId == killed.KillingTestId);
    }

    [Fact]
    public async Task A_test_filter_that_matches_nothing_reports_what_was_found()
    {
        await using MtpTestRunner runner = NewRunner(filter: "Category=NoSuchCategory");

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Empty(coverage.Tests);
        Assert.Equal(7, coverage.Discovered);
        Assert.Equal(0, runner.CoverageRequests);
        await Assert.ThrowsAsync<NoTestsSelectedException>(() =>
            MutantScheduler.RunAsync([.. sample.Mutants.Select(Copy)], runner, new SchedulerOptions { Concurrency = 1 }, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Batched_coverage_makes_one_request_per_batch_and_keeps_every_mutant_and_hit()
    {
        await using MtpTestRunner exact = NewRunner();
        await using MtpTestRunner batched = NewRunner(concurrency: 2, batchSize: 3);

        CoverageResult one = await exact.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        CoverageResult many = await batched.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(7, exact.CoverageRequests);
        Assert.Equal(3, batched.CoverageRequests);
        // Uids differ between sandboxes; names do not.
        Assert.Equal(one.Tests.Select(t => t.DisplayName).Order(StringComparer.Ordinal), many.Tests.Select(t => t.DisplayName).Order(StringComparer.Ordinal));
        Assert.All(many.Tests, t => Assert.True(t.Passed, t.DisplayName));
        // A test is attributed at least what it reaches itself: every mutant a test reaches still runs that test.
        foreach (TestCoverage test in one.Tests)
        {
            TestCoverage same = many.Tests.Single(t => t.DisplayName == test.DisplayName);
            Assert.Superset(new HashSet<int>(test.CoveredMutantIds), new HashSet<int>(same.CoveredMutantIds));
        }

        // The hit counts add up to the same totals, so hit limits do not change.
        Assert.Equal(Totals(one).OrderBy(p => p.Key), Totals(many).OrderBy(p => p.Key));
        Assert.True(many.RunOverhead >= TimeSpan.Zero);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5_000, 1)]
    [InlineData(5_001, 2)]
    [InlineData(1_000_000, 100)]
    public void Many_more_tests_have_coverage_of_their_own_where_a_request_is_cheap(int tests, int batch) =>
        MtpTestRunner.CoverageBatchSizeFor(tests, cheap: true).ShouldBe(batch);

    [Theory]
    [InlineData(7, 1)]
    [InlineData(256, 1)]
    [InlineData(257, 2)]
    [InlineData(10_200, 40)]
    [InlineData(1_000_000, 100)]
    public void The_coverage_batch_grows_with_the_suite_so_the_requests_stay_few(int tests, int batch)
    {
        Assert.Equal(batch, MtpTestRunner.CoverageBatchSizeFor(tests));
        Assert.True((tests + batch - 1) / batch <= Math.Max(MtpTestRunner.ExactCoverageLimit, tests / MtpTestRunner.MaxCoverageBatchSize + 1));
    }

    private static Dictionary<int, long> Totals(CoverageResult coverage)
    {
        var totals = new Dictionary<int, long>();
        foreach (TestCoverage test in coverage.Tests.Where(t => t.HitCounts is not null))
        {
            for (int i = 0; i < test.CoveredMutantIds.Count; i++)
            {
                totals[test.CoveredMutantIds[i]] = totals.GetValueOrDefault(test.CoveredMutantIds[i]) + test.HitCounts![i];
            }
        }

        return totals;
    }

    internal static Mutant Copy(Mutant m) => new()
    {
        Id = m.Id,
        Key = m.Key,
        MutatorId = m.MutatorId,
        Description = m.Description,
        FilePath = m.FilePath,
        Location = m.Location,
        OriginalText = m.OriginalText,
        ReplacementText = m.ReplacementText,
        RunsOncePerProcess = m.RunsOncePerProcess,
        NeedsFreshHost = m.NeedsFreshHost,
        CoveredByReads = m.CoveredByReads,
    };
}
