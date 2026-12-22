using MutateNet.Core;

namespace MutateNet.Mtp.Tests;

/// <summary>The runner's timings, and runs stopped at their first failure not leaking into the next run.</summary>
public sealed class MtpPerformanceTests(SampleFixture sample)
{
    private int MutantOn(int line, string replacement) =>
        sample.Mutants.First(m => m.Location.StartLine == line && m.ReplacementText.Contains(replacement, StringComparison.Ordinal)).Id;

    [Fact]
    public async Task The_runner_records_sandbox_host_discovery_and_coverage_timings()
    {
        var timings = new RunTimings();
        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = sample.TestApplication,
            MutatedAssemblyPath = sample.MutatedAssembly,
            MutantCount = sample.Mutants.Count,
            WorkingDirectory = sample.NewWorkingDirectory(),
            Concurrency = 1,
            Timings = timings,
        });

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, timings["sandbox copy"]!.Count);
        Assert.Contains("files linked", timings["sandbox copy"]!.Note, StringComparison.Ordinal);
        Assert.Equal(1, timings["host start"]!.Count);
        Assert.True(timings["host start"]!.Total > TimeSpan.Zero);
        Assert.Equal(1, timings["discovery"]!.Count);
        Assert.Equal(runner.CoverageRequests, timings["coverage request"]!.Count);
        Assert.Equal(coverage.Tests.Count, timings["coverage request"]!.Count);
    }

    [Fact]
    public async Task A_kill_never_decides_the_next_run_on_the_same_host()
    {
        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = sample.TestApplication,
            MutatedAssemblyPath = sample.MutatedAssembly,
            MutantCount = sample.Mutants.Count,
            WorkingDirectory = sample.NewWorkingDirectory(),
            Concurrency = 1,
        });
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        int killed = MutantOn(5, "-");
        int survives = MutantOn(26, ">=");

        // Every test, one host: each kill stops its run early while the host may still report on it.
        for (int i = 0; i < 15; i++)
        {
            MutantRunResult kill = await runner.RunMutantAsync(killed, all, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            MutantRunResult next = await runner.RunMutantAsync(survives, all, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.Equal(MutantStatus.Killed, kill.Status);
            Assert.Equal(MutantStatus.Survived, next.Status);
        }

        Assert.Equal(1, runner.HostsStarted);
    }
}
