using MutateNet.Core;

namespace MutateNet.Mtp.Tests;

/// <summary>End to end on samples/Calculator: warm server-mode hosts run the real xUnit v3 tests against the mutated assembly.</summary>
public sealed class MtpTestRunnerTests(SampleFixture sample)
{
    private MtpTestRunner NewRunner(int concurrency = 1) => new(new MtpTestRunnerOptions
    {
        TestApplicationPath = sample.TestApplication,
        MutatedAssemblyPath = sample.MutatedAssembly,
        MutantCount = sample.Mutants.Count,
        WorkingDirectory = sample.NewWorkingDirectory(),
        Concurrency = concurrency,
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

        Assert.Equal(MutantStatus.Timeout, loop.Status);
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
}
