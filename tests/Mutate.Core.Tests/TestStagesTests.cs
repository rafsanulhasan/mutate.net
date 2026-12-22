using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

public sealed class TestStagesTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static TimeSpan[] Durations(params double[] ms) => [.. ms.Select(Ms)];

    [Fact]
    public void Without_a_measured_overhead_everything_is_one_stage() =>
        Assert.Equal([4], TestStages.Split(Durations(1, 2, 500, 900), TimeSpan.Zero));

    [Fact]
    public void One_stage_when_turned_off_or_for_a_single_test()
    {
        Assert.Equal([4], TestStages.Split(Durations(1, 2, 500, 900), Ms(20), maxStages: 1));
        Assert.Equal([1], TestStages.Split(Durations(900), Ms(20)));
        Assert.Equal([0], TestStages.Split([], Ms(20)));
    }

    [Fact]
    public void Fast_suites_stay_in_one_request()
    {
        // 30 tests of 1 ms: the tail past the first stage costs less than a request.
        Assert.Equal([30], TestStages.Split(Durations([.. Enumerable.Repeat(1.0, 30)]), Ms(25)));
    }

    [Fact]
    public void Slow_integration_tests_get_stages_of_their_own()
    {
        // Unit tests of a few ms, a 130 ms service test, then two end-to-end tests of half a second.
        TimeSpan[] durations = Durations(1, 1, 2, 3, 5, 8, 130, 480, 540);
        IReadOnlyList<int> stages = TestStages.Split(durations, Ms(30));
        Assert.Equal([6, 7, 9], stages);
    }

    [Fact]
    public void Stages_grow_geometrically_and_stop_at_the_maximum()
    {
        TimeSpan[] durations = Durations([.. Enumerable.Repeat(50.0, 40)]);
        IReadOnlyList<int> stages = TestStages.Split(durations, Ms(10), maxStages: 3);
        Assert.Equal(3, stages.Count);
        Assert.Equal(40, stages[^1]);
        // First stage: up to the 20 ms floor, so one test; second: up to 4 x (50 + 10) = 240 ms, so four tests.
        Assert.Equal([1, 5, 40], stages);
    }

    [Fact]
    public void A_short_tail_joins_the_stage_before()
    {
        // The second test would start a stage, but 10 ms of tests are not worth a 20 ms request; 30 ms are.
        Assert.Equal([2], TestStages.Split(Durations(15, 10), Ms(20)));
        Assert.Equal([1, 2], TestStages.Split(Durations(15, 30), Ms(20)));
    }

    /// <summary>A runner that records every request and kills a mutant with the tests listed for it.</summary>
    private sealed class RecordingRunner(CoverageResult coverage, Dictionary<int, string> killers) : ITestRunner
    {
        public ConcurrentQueue<(int Mutant, IReadOnlyList<string> Tests, TimeSpan Timeout, bool Fresh)> Calls { get; } = new();

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Calls.Enqueue((mutantId, testIds, timeout, freshHost));
            return Task.FromResult(killers.TryGetValue(mutantId, out string? killer) && testIds.Contains(killer)
                ? new MutantRunResult(MutantStatus.Killed, killer, Ms(10))
                : new MutantRunResult(MutantStatus.Survived, null, Ms(10)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static Mutant M(int id, bool once = false) => new()
    {
        RunsOncePerProcess = once,
        Id = id,
        Key = default,
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
    };

    private static TestCoverage T(string id, double ms, params int[] mutants) => new(id, id, Passed: true, Ms(ms), mutants);

    private static CoverageResult Coverage(TimeSpan overhead, params int[] mutants) => new(
        [T("unit1", 1, mutants), T("unit2", 2, mutants), T("service", 130, mutants), T("e2e1", 480, mutants), T("e2e2", 540, mutants)], [])
    {
        RunOverhead = overhead,
    };

    [Fact]
    public async Task A_kill_by_a_fast_test_skips_the_slow_stages()
    {
        Mutant[] mutants = [M(1)];
        var runner = new RecordingRunner(Coverage(Ms(30), 1), new() { [1] = "unit2" });
        var timings = new RunTimings();

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Timings = timings }, null, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Killed, mutants[0].Status);
        Assert.Equal("unit2", mutants[0].KillingTest);
        (int _, IReadOnlyList<string> tests, TimeSpan timeout, bool fresh) = Assert.Single(runner.Calls);
        Assert.Equal(["unit1", "unit2"], tests);
        Assert.False(fresh);
        // The stage's limit comes from its own tests: (3 ms + 30 ms) x 1.5 + 5 s.
        Assert.Equal(TimeSpan.FromSeconds(5) + Ms(49.5), timeout);
        Assert.Equal(10, mutants[0].TestMilliseconds);
        Assert.Equal(2, timings["stages skipped"]!.Count);
        Assert.Equal(Ms(1150), timings["stages skipped"]!.Total);
        Assert.Equal(1, timings["mutant killed"]!.Count);
    }

    [Fact]
    public async Task A_survivor_runs_every_stage_and_adds_up_their_time()
    {
        Mutant[] mutants = [M(1), M(2)];
        var runner = new RecordingRunner(Coverage(Ms(30), 1, 2), new() { [2] = "e2e2" });

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Concurrency = 1 }, null, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Survived, mutants[0].Status);
        Assert.Equal(30, mutants[0].TestMilliseconds);
        Assert.Equal(MutantStatus.Killed, mutants[1].Status);
        Assert.Equal("e2e2", mutants[1].KillingTest);
        Assert.Equal(
            [["unit1", "unit2"], ["service"], ["e2e1", "e2e2"]],
            runner.Calls.Where(c => c.Mutant == 1).Select(c => c.Tests.ToArray()));
        Assert.Equal(3, runner.Calls.Count(c => c.Mutant == 2));
    }

    [Fact]
    public async Task One_request_with_stages_turned_off_or_no_overhead()
    {
        Mutant[] mutants = [M(1), M(2)];
        var off = new RecordingRunner(Coverage(Ms(30), 1), []);
        await MutantScheduler.RunAsync([mutants[0]], off, new SchedulerOptions { MaxTestStages = 1 }, null, TestContext.Current.CancellationToken);
        Assert.Equal(5, Assert.Single(off.Calls).Tests.Count);

        var unmeasured = new RecordingRunner(Coverage(TimeSpan.Zero, 2), []);
        await MutantScheduler.RunAsync([mutants[1]], unmeasured, new SchedulerOptions(), null, TestContext.Current.CancellationToken);
        Assert.Equal(5, Assert.Single(unmeasured.Calls).Tests.Count);
    }

    [Fact]
    public async Task Mutants_that_need_a_fresh_host_run_in_one_request()
    {
        Mutant[] mutants = [M(1, once: true)];
        var runner = new RecordingRunner(Coverage(Ms(30), 1), []);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        (int _, IReadOnlyList<string> tests, TimeSpan _, bool fresh) = Assert.Single(runner.Calls);
        Assert.True(fresh);
        Assert.Equal(5, tests.Count);
    }

    [Fact]
    public void Run_timings_sum_count_and_keep_the_longest()
    {
        var timings = new RunTimings();
        timings.Add("host start", Ms(300));
        timings.Add("host start", Ms(500));
        timings.Note("sandbox copy", "3 files");
        using (timings.Measure("discovery"))
        {
        }

        TimingEntry start = timings["host start"]!;
        Assert.Equal((Ms(800), 2, Ms(500), Ms(400)), (start.Total, start.Count, start.Max, start.Mean));
        Assert.Equal(["host start", "sandbox copy", "discovery"], timings.Entries.Select(e => e.Name));
        Assert.Equal("3 files", timings["sandbox copy"]!.Note);
        Assert.Null(timings["nothing"]);
        string text = timings.Format();
        Assert.Contains("host start", text, StringComparison.Ordinal);
        Assert.Contains("2 x", text, StringComparison.Ordinal);
        Assert.Contains("3 files", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_phases_carry_the_run_timings()
    {
        var timings = new RunTimings();
        timings.Add("host start", Ms(300));
        timings.Add("host start", Ms(500));
        MutationReport report = MutationReport.Create("1.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [], timings: timings);
        ReportPhase phase = Assert.Single(report.Phases);
        Assert.Equal(("run:host start", 800d, 2), (phase.Name, phase.Milliseconds, phase.Count));
    }

    [Theory]
    [InlineData(4, 8, 0.25, 8)]
    [InlineData(4, 8, 0.71, 6)]
    [InlineData(4, 24, 0.5, 8)]
    [InlineData(4, 8, 1.2, 4)]
    [InlineData(4, null, 0.25, 4)]
    [InlineData(4, 3, 0.25, 4)]
    public void Automatic_concurrency_adds_hosts_while_the_cores_are_idle(int current, int? max, double utilization, int expected) =>
        Assert.Equal(expected, MutantScheduler.AutoConcurrency(current, max, utilization));

    [Fact]
    public async Task The_scheduler_reports_the_concurrency_it_chose()
    {
        Mutant[] mutants = [M(1), M(2)];
        CoverageResult coverage = Coverage(Ms(30), 1, 2) with { HostCpuUtilization = 0.25 };
        var runner = new RecordingRunner(coverage, []);
        var reports = new List<SchedulerProgress>();

        SchedulerResult result = await MutantScheduler.RunAsync(
            mutants, runner, new SchedulerOptions { Concurrency = 2, MaxConcurrency = 6 }, new SyncProgress(reports.Add), TestContext.Current.CancellationToken);

        Assert.Equal(6, result.Concurrency);
        Assert.Equal(0.25, result.HostCpuUtilization);
        Assert.Equal(6, reports[0].Concurrency);
    }

    private sealed class SyncProgress(Action<SchedulerProgress> report) : IProgress<SchedulerProgress>
    {
        public void Report(SchedulerProgress value)
        {
            lock (this)
            {
                report(value);
            }
        }
    }
}
