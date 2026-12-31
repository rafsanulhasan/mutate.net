using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

/// <summary>The scheduler's bookkeeping: times, limits, order, statuses and reasons.</summary>
public sealed class MutantSchedulerDetailTests
{
    private static Mutant M(int id, MutantStatus status = MutantStatus.Pending, string file = "a.cs") => new()
    {
        Id = id,
        Key = MutantKeyBuilder.Create().Append(id).Build(),
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = file,
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
        Status = status,
    };

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static TestCoverage T(string id, double ms, params int[] mutants) => new(id, "Name." + id, Passed: true, Ms(ms), mutants, Fingerprint: "f-" + id);

    private static MutantRunResult Killed(string by) => new(MutantStatus.Killed, by, Ms(1));

    private static readonly MutantRunResult s_survived = new(MutantStatus.Survived, null, Ms(1));

    private sealed class Clock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private sealed class Progress(Action<SchedulerProgress> report) : IProgress<SchedulerProgress>
    {
        public void Report(SchedulerProgress value) => report(value);
    }

    private sealed record Call(int Mutant, string[] Tests, TimeSpan Timeout, bool FreshHost, int HitLimit);

    /// <summary>A runner whose answers are functions; <see cref="Calls"/> has every request in order.</summary>
    private sealed class Runner(CoverageResult coverage) : ITestRunner
    {
        public Func<Call, Task<MutantRunResult>> Run { get; init; } = _ => Task.FromResult(s_survived);

        public Action DuringCoverage { get; init; } = () => { };

        public Func<int[]> Doubtful { get; init; } = () => [];

        public ConcurrentQueue<Call> Calls { get; } = new();

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
        {
            DuringCoverage();
            return Task.FromResult(coverage);
        }

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
        {
            var call = new Call(mutantId, [.. testIds], timeout, freshHost, hitLimit);
            Calls.Enqueue(call);
            return Run(call);
        }

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<int>>(Doubtful());

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static Task<SchedulerResult> Run(IReadOnlyList<Mutant> mutants, Runner runner, SchedulerOptions? options = null, Action<SchedulerProgress>? progress = null) =>
        MutantScheduler.RunAsync(mutants, runner, options ?? new SchedulerOptions { Concurrency = 1 }, progress is null ? null : new Progress(progress), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Without_tests_nothing_covers_a_mutant()
    {
        Mutant mutant = M(1);

        SchedulerResult result = await Run([mutant], new Runner(new CoverageResult([], [])));

        Assert.Equal((MutantStatus.NoCoverage, "No test reaches this code.", 0), (mutant.Status, mutant.StatusReason, mutant.CoveringTests));
        Assert.Equal((0, 0), (result.Tests, result.Tested));
        Assert.Empty(result.FlakyTests);
        Assert.Empty(new SchedulerResult(1, default, default, 1).FlakyTests);
    }

    [Fact]
    public async Task A_filter_that_leaves_some_tests_is_no_error()
    {
        SchedulerResult result = await Run([M(1)], new Runner(new CoverageResult([T("a", 1, 1)], []) { Discovered = 9 }));

        Assert.Equal((1, 1), (result.Tests, result.Tested));
    }

    [Fact]
    public async Task Each_phase_reports_its_own_time_and_memory()
    {
        const int Large = 256 * 1024 * 1024;
        var clock = new Clock();
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2)], []))
        {
            DuringCoverage = () =>
            {
                clock.Advance(Ms(5000));
                GC.KeepAlive(GC.AllocateUninitializedArray<byte>(Large));
            },
            Run = _ =>
            {
                clock.Advance(Ms(300));
                GC.KeepAlive(new byte[10_000_000]);
                return Task.FromResult(s_survived);
            },
        };
        var timings = new RunTimings();

        SchedulerResult result = await Run([M(1), M(2)], runner, new SchedulerOptions { Concurrency = 1, Clock = clock, Timings = timings });

        Assert.Equal((Ms(5000), Ms(600)), (result.CoverageTime, result.MutantTime));
        // The runtime's count lags a little behind.
        Assert.True(result.CoverageUse!.Value.AllocatedBytes >= Large / 2);
        Assert.InRange(result.MutantUse!.Value.AllocatedBytes, 10_000_000, Large / 2);
        Assert.Equal(new TimingEntry("mutant run", Ms(600), 2, Ms(300)), timings["mutant run"]);
        // Everything ran in one request, so there are no stages to report.
        Assert.Equal(["mutant run", "mutant survived"], timings.Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task Stages_that_all_ran_skipped_nothing()
    {
        var coverage = new CoverageResult([T("unit", 1, 1), T("slow", 500, 1)], []) { RunOverhead = Ms(30) };
        var timings = new RunTimings();

        await Run([M(1)], new Runner(coverage), new SchedulerOptions { Timings = timings });

        Assert.Equal(new TimingEntry("staged mutant", Ms(2), 1, Ms(2)), timings["staged mutant"]);
        Assert.Null(timings["stages skipped"]);
    }

    [Fact]
    public async Task Each_stage_gets_the_time_limit_of_its_own_tests()
    {
        var coverage = new CoverageResult([T("unit", 10, 1), T("service", 100, 1), T("slow", 500, 1), T("slower", 600, 1)], []) { RunOverhead = Ms(30) };
        var runner = new Runner(coverage);

        await Run([M(1)], runner, new SchedulerOptions { TimeoutFactor = 2, TimeoutBase = Ms(1000) });

        Assert.Equal([["unit"], ["service"], ["slow", "slower"]], runner.Calls.Select(c => c.Tests));
        Assert.Equal([Ms(1080), Ms(1260), Ms(3260)], runner.Calls.Select(c => c.Timeout));
    }

    [Fact]
    public async Task Each_verdict_says_why()
    {
        var results = new Dictionary<int, MutantRunResult>
        {
            [1] = new(MutantStatus.Timeout, null, Ms(1)),
            [2] = new(MutantStatus.Timeout, null, Ms(1), "stuck"),
            [3] = new(MutantStatus.RuntimeError, null, Ms(1)),
            [4] = new(MutantStatus.RuntimeError, null, Ms(1), "crashed"),
            [5] = new(MutantStatus.HitLimit, null, Ms(1), "loops"),
            [6] = new(MutantStatus.Killed, "a", Ms(1), "whatever"),
            [7] = new(MutantStatus.Killed, "unknown", Ms(1)),
            [8] = new(MutantStatus.Killed, null, Ms(1)),
        };
        Mutant[] mutants = [.. results.Keys.Select(id => M(id))];
        var runner = new Runner(new CoverageResult([T("a", 100, [.. results.Keys])], [])) { Run = c => Task.FromResult(results.GetValueOrDefault(c.Mutant, s_survived)) };

        await Run(mutants, runner, new SchedulerOptions { TimeoutFactor = 2, TimeoutBase = Ms(1000) });

        Assert.Equal(
            [
                "Did not finish within 1200 ms. A second look with higher limits confirmed it.", "stuck A second look with higher limits confirmed it.", "The test host failed without reporting a test result.", "crashed",
                "loops A second look with higher limits confirmed it.", null, null, null,
            ],
            mutants.Select(m => m.StatusReason));
        // The full name of the test, or what the runner called it when the coverage pass did not see it.
        Assert.Equal(["Name.a", "unknown", null], mutants[5..].Select(m => m.KillingTest));
        Assert.Equal(results.Values.Select(r => r.Status), mutants.Select(m => m.Status));
    }

    [Fact]
    public async Task The_longest_jobs_go_first_and_equal_ones_in_the_order_of_the_code()
    {
        var runner = new Runner(new CoverageResult([T("b", 10, 1, 2, 3, 4), T("a", 10, 2, 4), T("c", 1, 3)], []));

        await Run([M(1), M(2), M(3), M(4)], runner);

        Assert.Equal([2, 4, 3, 1], runner.Calls.Select(c => c.Mutant));
        // Fastest first, then by id.
        Assert.Equal(["a", "b"], runner.Calls.First().Tests);
        Assert.Equal(["c", "b"], runner.Calls.Single(c => c.Mutant == 3).Tests);
    }

    [Fact]
    public async Task No_more_mutants_run_at_once_than_asked_and_as_many_as_asked()
    {
        int[] ids = [.. Enumerable.Range(1, 40)];
        int running = 0, most = 0;
        var inTurn = new Runner(new CoverageResult([T("a", 1, ids)], []))
        {
            Run = async _ =>
            {
                most = Math.Max(most, Interlocked.Increment(ref running));
                await Task.Yield();
                Interlocked.Decrement(ref running);
                return s_survived;
            },
        };
        await Run([.. ids.Select(id => M(id))], inTurn, new SchedulerOptions { Concurrency = 1 });
        Assert.Equal(1, most);

        // Each of the three waits for the other two.
        int arrived = 0;
        var met = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var together = new Runner(new CoverageResult([T("a", 1, 1, 2, 3)], []))
        {
            Run = async _ =>
            {
                if (Interlocked.Increment(ref arrived) == 3)
                {
                    met.SetResult();
                }

                await met.Task.WaitAsync(TimeSpan.FromSeconds(20));
                return s_survived;
            },
        };
        await Run([M(1), M(2), M(3)], together, new SchedulerOptions { Concurrency = 3 });
        Assert.Equal(3, arrived);
    }

    [Fact]
    public async Task A_cancelled_run_starts_no_more_mutants()
    {
        using var cancel = new CancellationTokenSource();
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2, 3)], []))
        {
            Run = _ =>
            {
                cancel.Cancel();
                return Task.FromResult(s_survived);
            },
        };

        SchedulerResult? result = null;
        await Should.NotThrowAsync(async () =>
            result = await MutantScheduler.RunAsync([M(1), M(2), M(3)], runner, new SchedulerOptions { Concurrency = 1 }, null, cancel.Token));

        Assert.Multiple(
            () => runner.Calls.Count.ShouldBe(1),
            () => result!.Stopped.ShouldBeTrue());
    }

    [Fact]
    public async Task Mutants_that_end_at_the_same_time_are_all_counted()
    {
        int[] ids = [.. Enumerable.Range(1, 400)];
        var coverage = new CoverageResult([T("a", 1, ids)], []);
        using var pairs = new Barrier(2);
        var counts = new ConcurrentQueue<int>();
        var runner = new Runner(coverage) { Run = _ => MeetAsync(pairs) };

        await Run([.. ids.Select(id => M(id))], runner, new SchedulerOptions { Concurrency = 2 }, p => counts.Enqueue(p.Done));

        Assert.Equal(Enumerable.Range(0, 401), counts.Order());
    }

    /// <summary>Holds a mutant until the other one that runs beside it is here too, so both end together.</summary>
    private static async Task<MutantRunResult> MeetAsync(Barrier pairs)
    {
        await Task.Yield();
        pairs.SignalAndWait(TimeSpan.FromSeconds(5));
        return s_survived;
    }

    [Fact]
    public async Task Mutants_the_time_budget_leaves_out_at_the_same_time_are_all_counted()
    {
        int[] ids = [.. Enumerable.Range(1, 200)];
        using var clock = new PairingClock();

        SchedulerResult result = await Run([.. ids.Select(id => M(id))], new Runner(new CoverageResult([T("a", 1, ids)], [])), new SchedulerOptions { Concurrency = 2, TimeBudget = TimeSpan.Zero, Clock = clock }, _ => clock.Pairing = true);

        Assert.Equal((0, 200), (result.Tested, result.Untested));
    }

    /// <summary>Every mutant looks at the clock before it starts; this one lets them pass two at a time.</summary>
    private sealed class PairingClock : TimeProvider, IDisposable
    {
        private readonly Barrier _pairs = new(2);
        private int _left = 200;

        public bool Pairing { get; set; }

        public override long GetTimestamp()
        {
            if (Pairing && Interlocked.Decrement(ref _left) >= 0)
            {
                _pairs.SignalAndWait(TimeSpan.FromSeconds(5));
            }

            return 0;
        }

        public void Dispose() => _pairs.Dispose();
    }

    [Fact]
    public async Task A_second_run_replaces_the_verdict_and_leaves_the_progress_at_the_total()
    {
        Mutant[] mutants = [M(1), M(2)];
        var answers = new Queue<MutantRunResult>([Killed("a"), Killed("a"), s_survived]);
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2)], [])) { Run = _ => Task.FromResult(answers.Dequeue()), Doubtful = () => [2] };
        var done = new List<(int, int, int?)>();
        var cache = ResultCache.Empty();

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Concurrency = 1, Cache = cache, ConfirmKills = 0 }, p => done.Add((p.Done, p.Total, p.InDoubt)));

        Assert.Equal([(0, 2, null), (1, 2, null), (2, 2, null), (2, 2, 1), (2, 2, 1)], done);
        Assert.Equal([1, 2, 2], runner.Calls.Select(c => c.Mutant));
        Assert.Equal((MutantStatus.Survived, null), (mutants[1].Status, mutants[1].KillingTest));
        Assert.True(cache.TryReuse(mutants[1], [T("a", 1)], out MutantStatus status, out _));
        Assert.Equal((MutantStatus.Survived, 2), (status, result.Tested));
    }

    [Fact]
    public async Task A_doubtful_verdict_the_time_budget_leaves_untested_is_not_reused()
    {
        var clock = new Clock();
        Mutant[] mutants = [M(1), M(2)];
        var cache = ResultCache.Empty();
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2)], []))
        {
            Run = _ => Task.FromResult(Killed("a")),
            Doubtful = () =>
            {
                clock.Advance(Ms(1500));
                return [2];
            },
        };

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Concurrency = 1, Clock = clock, Cache = cache, TimeBudget = Ms(1500) });

        Assert.Equal((MutantStatus.Ignored, "Not tested: the --time-budget of 1.5s ran out before it started.", null), (mutants[1].Status, mutants[1].StatusReason, mutants[1].KillingTest));
        Assert.Equal((1, 1), (result.Tested, result.Untested));
        Assert.True(cache.TryReuse(mutants[0], [T("a", 1)], out _, out _));
        Assert.False(cache.TryReuse(mutants[1], [T("a", 1)], out _, out _));
    }

    [Fact]
    public async Task A_mutant_that_never_started_keeps_what_the_cache_knew()
    {
        var cache = ResultCache.Empty();
        cache.Record(M(1, MutantStatus.Survived), [T("old", 1)]);

        await Run([M(1)], new Runner(new CoverageResult([T("a", 1, 1)], [])), new SchedulerOptions { Cache = cache, TimeBudget = TimeSpan.Zero });

        // The verdict of the earlier tests: right again once they are back.
        Assert.True(cache.TryReuse(M(1), [T("old", 1)], out MutantStatus status, out _));
        Assert.Equal(MutantStatus.Survived, status);
    }

    [Fact]
    public async Task A_reused_verdict_brings_its_reason_and_the_next_mutants_still_run()
    {
        var cache = ResultCache.Empty();
        Mutant earlier = M(2, MutantStatus.HitLimit);
        earlier.StatusReason = "Hit limit reached: earlier";
        cache.Record(earlier, [T("a", 1)]);
        Mutant[] mutants = [M(1, MutantStatus.CompileError), M(2), M(3)];
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2, 3)], []));

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Cache = cache });

        Assert.Equal((MutantStatus.HitLimit, "Hit limit reached: earlier", true), (mutants[1].Status, mutants[1].StatusReason, mutants[1].Reused));
        Assert.Equal([3], runner.Calls.Select(c => c.Mutant));
        Assert.Equal((1, 1), (result.Reused, result.Tested));
    }

    [Fact]
    public async Task Mutants_out_of_scope_say_so_and_the_next_ones_still_run()
    {
        // 1 and 3: old code, 1 without a test. 2 and 4: changed code, 2 without a test.
        Mutant[] mutants = [M(1, file: "old.cs"), M(2), M(3, file: "old.cs"), M(4)];
        var seen = new Dictionary<int, string[]>();
        var runner = new Runner(new CoverageResult([T("slow", 9, 3, 4), T("fast", 1, 3, 4)], []));

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions
        {
            InScope = (mutant, tests) =>
            {
                seen[mutant.Id] = [.. tests.Select(t => t.TestId)];
                return mutant.FilePath == "a.cs";
            },
        });

        Assert.Equal([MutantStatus.Ignored, MutantStatus.NoCoverage, MutantStatus.Ignored, MutantStatus.Survived], mutants.Select(m => m.Status));
        Assert.Equal(["Out of scope for this run.", "No test reaches this code.", "Out of scope for this run.", null], mutants.Select(m => m.StatusReason));
        Assert.Equal(2, result.OutOfScope);
        Assert.Empty(seen[1]);
        Assert.Equal(["slow", "fast"], seen[3]); // as the coverage pass gave them
    }

    [Fact]
    public async Task One_test_that_passes_only_once_per_process_asks_for_a_fresh_one()
    {
        var runner = new Runner(new CoverageResult([T("a", 1, 1), T("b", 1, 1) with { Repeatable = false }], []));

        await Run([M(1)], runner);

        Assert.True(Assert.Single(runner.Calls).FreshHost);
    }

    [Fact]
    public async Task Hits_outside_any_test_count_and_a_short_list_counts_as_far_as_it_goes()
    {
        var coverage = new CoverageResult(
            [T("a", 1, 1, 2) with { HitCounts = [20] }, T("b", 1, 1) with { HitCounts = [3, 99] }],
            StaticMutantIds: [2, 1],
            StaticHitCounts: [50, 7]);
        var runner = new Runner(coverage);

        await Run([M(1), M(2)], runner, new SchedulerOptions { Concurrency = 1, HitLimitFactor = 100 });

        Assert.Equal([3000, 5000], runner.Calls.OrderBy(c => c.Mutant).Select(c => c.HitLimit));
    }

    [Theory]
    [InlineData(0, 1000, 0, 1)] // on, so never "no limit"
    [InlineData(2, 5, 3, 6)]
    [InlineData(2, 5, 2, 5)]
    [InlineData(1, 5, int.MaxValue, int.MaxValue)]
    [InlineData(1, 5, long.MaxValue, int.MaxValue)]
    [InlineData(-1, 5, 100, 0)]
    public void The_hit_limit_stays_within_a_count(double factor, int floor, long hits, int expected)
    {
        if (factor == 0)
        {
            (factor, floor) = (0.001, 0);
        }

        Assert.Equal(expected, MutantScheduler.HitLimit(hits, new SchedulerOptions { HitLimitFactor = factor, HitLimitFloor = floor }));
    }

    [Theory]
    [InlineData(4, 8, 0.0, 4)] // measured nothing
    [InlineData(4, 8, 0.000001, 8)]
    [InlineData(4, 8, 1.0, 4)]
    [InlineData(4, 4, 0.25, 4)]
    [InlineData(4, 8, 0.99, 5)]
    [InlineData(4, 8, null, 4)]
    public void Automatic_concurrency_stays_between_the_hosts_there_are_and_the_most(int current, int max, double? utilization, int expected) =>
        Assert.Equal(expected, MutantScheduler.AutoConcurrency(current, max, utilization));

    [Fact]
    public void A_run_uses_half_the_cores_by_default() =>
        Assert.Equal(Platform.HalfTheCores(Environment.ProcessorCount), new SchedulerOptions().Concurrency);

    [Fact]
    public void A_failed_baseline_names_the_first_ten_tests()
    {
        TestCoverage[] ten = [.. Enumerable.Range(1, 10).Select(i => Broken($"T{i}", null))];
        const string Names = "Tests fail without any mutant active: T1, T2, T3, T4, T5, T6, T7, T8, T9, T10";

        Assert.Equal(Names, new BaselineFailedException(ten).Message);
        Assert.Equal(Names + ", ...", new BaselineFailedException([.. ten, Broken("T11", null)]).Message);
    }

    private static TestCoverage Broken(string name, string? message) => new(name, name, Passed: false, TimeSpan.Zero, []) { FailureMessage = message };

    [Fact]
    public void Tests_that_fail_say_why()
    {
        string line = Environment.NewLine + "    ";
        string twelve = string.Join('\n', Enumerable.Range(1, 12));

        var several = new BaselineFailedException([Broken("Silent", " "), Broken("Sum", "expected 5\r\nbut was 6 \n"), Broken("B", "b"), Broken("C", "c"), Broken("D", "d")]);

        Assert.Multiple(
            () => several.Details.ShouldBe($"Sum:{line}expected 5{line}but was 6{Environment.NewLine}B:{line}b{Environment.NewLine}C:{line}c"),
            () => several.FailingTests.ShouldBe(["Silent", "Sum", "B", "C", "D"]),
            () => new BaselineFailedException([Broken("Silent", null)]).Details.ShouldBeNull(),
            () => new BaselineFailedException([Broken("Long", twelve)]).Details!.ShouldEndWith(line + "12"),
            () => new BaselineFailedException([Broken("Long", twelve + "\n13")]).Details!.ShouldEndWith($"{line}12{line}..."));
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        var runner = new Runner(new CoverageResult([], []));
        var options = new SchedulerOptions();
        async Task<string?> MissingAsync(IReadOnlyList<Mutant>? mutants, ITestRunner? to, SchedulerOptions? with) =>
            (await Assert.ThrowsAsync<ArgumentNullException>(() => MutantScheduler.RunAsync(mutants!, to!, with!, null, TestContext.Current.CancellationToken))).ParamName;

        Assert.Equal("mutants", await MissingAsync(null, runner, options));
        Assert.Equal("runner", await MissingAsync([], null, options));
        Assert.Equal("options", await MissingAsync([], runner, null));
    }

    // Kill confirmation.

    [Fact]
    public async Task Confirming_kills_takes_its_own_time_and_asks_within_the_time_limit()
    {
        var clock = new Clock();
        Mutant[] mutants = [M(1), M(2), M(3)];
        var coverage = new CoverageResult([T("a", 100, 1), T("b", 200, 2), T("c", 1, 3)], []) { RunOverhead = Ms(30) };
        var runner = new Runner(coverage)
        {
            Run = c =>
            {
                clock.Advance(Ms(10));
                return Task.FromResult(c.Mutant switch { 1 => Killed("a"), 2 => Killed("b"), _ => s_survived });
            },
        };

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Concurrency = 1, Clock = clock, ConfirmKills = 1, TimeoutFactor = 2, TimeoutBase = Ms(1000) });

        Call confirm = runner.Calls.Last();
        Assert.Equal(KillConfirmation.NoMutant, confirm.Mutant);
        Assert.Equal(["a", "b"], confirm.Tests);
        Assert.Equal(Ms((100 + 200 + 30) * 2 + 1000), confirm.Timeout);
        Assert.Equal(Ms(10), result.ConfirmTime);
        Assert.Equal((2, 0, 0), (result.ConfirmedKills, result.RetestedKills, result.UnconfirmedKills));
        Assert.Equal([true, true, false], mutants.Select(m => m.KillConfirmed));
        Assert.All(mutants, m => Assert.Null(m.StatusReason));
    }

    [Fact]
    public async Task Without_kills_there_is_nothing_to_confirm()
    {
        var runner = new Runner(new CoverageResult([T("a", 1, 1)], []));

        SchedulerResult result = await Run([M(1)], runner, new SchedulerOptions { ConfirmKills = 3 });

        Assert.Single(runner.Calls);
        Assert.Empty(result.FlakyTests);
    }

    [Fact]
    public async Task Kills_by_flaky_tests_are_judged_again_and_the_new_verdicts_are_kept()
    {
        // z and y fail on the original code too. 1: only z covers it. 2: c kills it as well. 3: z only, though c covers
        // it. 4: y only. 5: a kills it. 6: runs out of time without z.
        Mutant[] mutants = [M(1), M(2), M(3), M(4), M(5), M(6)];
        var coverage = new CoverageResult([T("z", 5, 1, 2, 3, 6), T("y", 6, 4), T("a", 7, 5), T("c", 8, 2, 3, 6)], []);
        string[] broken = ["z", "y"];
        var runner = new Runner(coverage)
        {
            Run = c => Task.FromResult(
                broken.FirstOrDefault(c.Tests.Contains) is { } flaky ? Killed(flaky)
                : c.Mutant == 2 ? Killed("c")
                : c.Mutant == 5 ? Killed("a")
                : c.Mutant == 6 ? new MutantRunResult(MutantStatus.Timeout, null, Ms(1))
                : s_survived),
        };
        var cache = ResultCache.Empty();

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Concurrency = 1, ConfirmKills = 1, Cache = cache, TimeoutFactor = 2, TimeoutBase = Ms(1000) });

        Assert.Equal(["Name.y", "Name.z"], result.FlakyTests);
        Assert.Equal((1, 5, 3), (result.ConfirmedKills, result.RetestedKills, result.UnconfirmedKills));
        Assert.Equal(
            [MutantStatus.Survived, MutantStatus.Killed, MutantStatus.Survived, MutantStatus.Survived, MutantStatus.Killed, MutantStatus.Timeout],
            mutants.Select(m => m.Status));
        Assert.Equal([null, "Name.c", null, null, "Name.a", null], mutants.Select(m => m.KillingTest));
        Assert.Equal([false, true, false, false, true, false], mutants.Select(m => m.KillConfirmed));
        Assert.Equal(
            [
                "Killed only by Name.z, which also fails without the mutant; no other test covers it.",
                null,
                "Killed first by Name.z, which also fails without the mutant; tested again without it.",
                "Killed only by Name.y, which also fails without the mutant; no other test covers it.",
                null,
                "Did not finish within 1016 ms. A second look with higher limits confirmed it. Killed first by Name.z, which also fails without the mutant; tested again without it.",
            ],
            mutants.Select(m => m.StatusReason));
        // Mutant 3 again, with its other test and that test's time.
        Call again = runner.Calls.Last(c => c.Mutant == 3);
        Assert.Equal(["c"], again.Tests);
        Assert.Equal(Ms(8 * 2 + 1000), again.Timeout);
        MutantStatus Cached(int id, params TestCoverage[] tests)
        {
            // The verdicts depend on the time limits too.
            Assert.True(cache.TryReuse(mutants[id - 1], [.. tests.Select(t => t with { Fingerprint = t.Fingerprint + "|time=2,1000" })], out MutantStatus status, out _));
            return status;
        }

        Assert.Equal(MutantStatus.Survived, Cached(1, T("z", 5)));
        Assert.Equal(MutantStatus.Survived, Cached(3, T("z", 5), T("c", 8)));
    }

    [Fact]
    public async Task A_killing_test_the_coverage_pass_did_not_see_goes_by_its_id()
    {
        Mutant mutant = M(1);
        var runner = new Runner(new CoverageResult([T("a", 100, 1)], [])) { Run = _ => Task.FromResult(Killed("row 7")) };

        SchedulerResult result = await Run([mutant], runner, new SchedulerOptions { ConfirmKills = 1, TimeoutFactor = 1, TimeoutBase = Ms(50) });

        Assert.Equal(["row 7"], result.FlakyTests);
        // Its time is not known, so only the margin is left.
        Assert.Equal(Ms(50), runner.Calls.First(c => c.Mutant == KillConfirmation.NoMutant).Timeout);
        // Without it the mutant is killed by it once more, which confirms nothing.
        Assert.Equal((MutantStatus.Killed, "row 7", false), (mutant.Status, mutant.KillingTest, mutant.KillConfirmed));
    }

    [Fact]
    public async Task Only_the_last_verdict_of_a_mutant_is_confirmed()
    {
        // First both are killed by a; run again, a goes first on its own, then b: 1 survives and b kills 2.
        Mutant[] mutants = [M(1), M(2)];
        var answers = new Queue<MutantRunResult>([Killed("a"), Killed("a"), s_survived, s_survived, s_survived, Killed("b"), s_survived]);
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2), T("b", 1, 1, 2)], [])) { Run = _ => Task.FromResult(answers.Dequeue()), Doubtful = () => [1, 2] };

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Concurrency = 1, ConfirmKills = 1 });

        Assert.Equal(["b"], runner.Calls.Last().Tests);
        Assert.Equal(1, result.ConfirmedKills);
        Assert.Equal([MutantStatus.Survived, MutantStatus.Killed], mutants.Select(m => m.Status));
    }

    [Fact]
    public async Task Finding_flaky_tests_stops_when_none_is_left()
    {
        var runner = new Runner(new CoverageResult([], [])) { Run = c => Task.FromResult(Killed(c.Tests[0])) };

        (IReadOnlySet<string> failing, IReadOnlySet<string> unfinished) = await KillConfirmation.CheckAsync(runner, ["b", "a"], _ => Ms(1), runs: 2, TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b"], failing.Order(StringComparer.Ordinal));
        Assert.Empty(unfinished);
        Assert.Equal([["a", "b"], ["b"]], runner.Calls.Select(c => c.Tests));
    }

    [Fact]
    public async Task Finding_flaky_tests_needs_a_runner_tests_and_a_limit()
    {
        var runner = new Runner(new CoverageResult([], []));
        async Task<string?> MissingAsync(ITestRunner? on, string[]? tests, Func<IReadOnlyCollection<string>, TimeSpan>? limit) =>
            (await Assert.ThrowsAsync<ArgumentNullException>(() => KillConfirmation.CheckAsync(on!, tests!, limit!, 1, TestContext.Current.CancellationToken))).ParamName;

        Assert.Equal("runner", await MissingAsync(null, [], _ => default));
        Assert.Equal("testIds", await MissingAsync(runner, null, _ => default));
        Assert.Equal("timeLimit", await MissingAsync(runner, [], null));
    }

    // Budgets.

    /// <summary>Two files, longer jobs in the second; the budget order takes a mutant from each file in turn.</summary>
    private static (Mutant[] Mutants, CoverageResult Coverage) TwoFiles() =>
        ([M(1), M(2), M(3), M(4, file: "b.cs"), M(5, file: "b.cs"), M(6, file: "b.cs")],
            new CoverageResult([T("t1", 1, 1), T("t2", 2, 2), T("t3", 3, 3), T("t4", 4, 4), T("t5", 5, 5), T("t6", 6, 6)], []));

    private static async Task<int[]> OrderAsync(SchedulerOptions options)
    {
        (Mutant[] mutants, CoverageResult coverage) = TwoFiles();
        var runner = new Runner(coverage);
        await Run(mutants, runner, options);
        return [.. runner.Calls.Select(c => c.Mutant)];
    }

    [Fact]
    public async Task A_time_budget_spreads_the_mutants_and_a_mutant_budget_alone_keeps_the_longest_first()
    {
        (Mutant[] mutants, _) = TwoFiles();
        int[] spread = [.. MutantBudget.Spread(mutants, m => m).Select(m => m.Id)];
        int[] longestFirst = [6, 5, 4, 3, 2, 1];
        TimeSpan hour = TimeSpan.FromHours(1);

        Assert.NotEqual(longestFirst, spread);
        Assert.Equal(longestFirst, await OrderAsync(new SchedulerOptions { Concurrency = 1 }));
        Assert.Equal(spread, await OrderAsync(new SchedulerOptions { Concurrency = 1, TimeBudget = hour }));
        Assert.Equal(spread, await OrderAsync(new SchedulerOptions { Concurrency = 1, TimeBudget = hour, MaxMutants = 6 }));
        Assert.Equal(spread[..4], await OrderAsync(new SchedulerOptions { Concurrency = 1, TimeBudget = hour, MaxMutants = 4 }));
        Assert.Equal(spread[..4].OrderDescending(), await OrderAsync(new SchedulerOptions { Concurrency = 1, MaxMutants = 4 }));
        Assert.Empty(await OrderAsync(new SchedulerOptions { Concurrency = 1, MaxMutants = -1 }));
    }

    [Fact]
    public async Task A_mutant_budget_that_covers_every_mutant_changes_nothing()
    {
        // Equal jobs: only the order of the code decides, unless the budget spreads them.
        Mutant[] Make() => [.. Enumerable.Range(1, 8).Select(id => M(id))];
        var coverage = new CoverageResult([T("a", 1, [.. Enumerable.Range(1, 8)])], []);
        var limited = new Runner(coverage);

        await Run(Make(), limited, new SchedulerOptions { Concurrency = 1, MaxMutants = 8 });

        Assert.NotEqual(Enumerable.Range(1, 8), MutantBudget.Spread(Make(), m => m).Select(m => m.Id));
        Assert.Equal(Enumerable.Range(1, 8), limited.Calls.Select(c => c.Mutant));
    }

    [Theory]
    [InlineData(5, null, "--max-mutants 5 left 1 untested (1 of 6 mutants that needed a test run).")]
    [InlineData(null, 5, "--time-budget 5s ran out with 1 not started (1 of 6 mutants that needed a test run).")]
    [InlineData(5, 4, "--max-mutants 5 left 1 untested; --time-budget 4s ran out with 1 not started (2 of 6 mutants that needed a test run).")]
    [InlineData(6, 6, null)]
    public async Task An_incomplete_run_says_which_budget_ran_out(int? most, int? seconds, string? reason)
    {
        var clock = new Clock();
        (Mutant[] mutants, CoverageResult coverage) = TwoFiles();
        var runner = new Runner(coverage)
        {
            Run = _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                return Task.FromResult(s_survived);
            },
        };

        SchedulerResult result = await Run(mutants, runner, new SchedulerOptions { Concurrency = 1, Clock = clock, MaxMutants = most, TimeBudget = seconds is { } s ? TimeSpan.FromSeconds(s) : null });

        Assert.Equal(reason, result.IncompleteReason);
        Assert.Equal(reason is not null, result.Incomplete);
        Assert.All(mutants.Where(m => m.Status == MutantStatus.Ignored && seconds is null), m => Assert.Equal("Not tested: outside the --max-mutants budget of 5.", m.StatusReason));
    }

    [Fact]
    public void Spread_takes_files_by_the_hash_of_their_name_and_groups_by_name_and_mutants_by_key()
    {
        static Mutant Make(int id, string file, string mutator, ulong key) => new()
        {
            Id = id, Key = new MutantKey(key), MutatorId = mutator, FilePath = file, Description = "", Location = default, OriginalText = "", ReplacementText = "",
        };
        string[] files = [.. new[] { "a.cs", "b.cs", "c.cs", "d.cs" }.OrderBy(f => MutantKeyBuilder.Create().Append(f).Build().Value)];
        Mutant[] mutants =
        [
            Make(9, files[2], "logic.x", 1),
            Make(8, files[1], "string.a", 1),
            Make(7, files[0], "string.a.b", 5),
            Make(6, files[0], "string.a", 4),
            Make(5, files[0], "arith.x", 7), // the same key as 4: the id decides
            Make(4, files[0], "arith.x", 7),
            Make(3, files[0], "arith.x", 6),
        ];

        Assert.Equal([3, 8, 9, 6, 4, 7, 5], MutantBudget.Spread(mutants, m => m).Select(m => m.Id));
        Assert.Equal("items", Assert.Throws<ArgumentNullException>(() => MutantBudget.Spread<Mutant>(null!, m => m)).ParamName);
        Assert.Equal("mutantOf", Assert.Throws<ArgumentNullException>(() => MutantBudget.Spread(mutants, null!)).ParamName);
    }

    [Fact]
    public void A_mutators_group_ends_at_its_first_dot()
    {
        Assert.Equal("a", MutantBudget.Group("a.b.c"));
        Assert.Equal("plain", MutantBudget.Group("plain"));
        Assert.Equal("", MutantBudget.Group(".x"));
        Assert.Equal("mutatorId", Assert.Throws<ArgumentNullException>(() => MutantBudget.Group(null!)).ParamName);
    }

    [Theory]
    [InlineData("5:30", 330_000)]
    [InlineData("05:30", 330_000)]
    [InlineData("12:00:01", 43_201_000)]
    [InlineData("5m20ms", 300_020)]
    public void Durations_in_other_forms_parse(string text, long milliseconds)
    {
        Assert.True(MutantBudget.TryParseDuration(text, out TimeSpan duration));
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), duration);
    }

    [Fact]
    public void The_longest_duration_a_TimeSpan_holds_parses()
    {
        Assert.True(MutantBudget.TryParseDuration("922337203685477ms", out TimeSpan duration));
        Assert.True(duration > TimeSpan.MaxValue - TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0:00:00")]
    [InlineData("5m3")]
    [InlineData("1:60:00")]
    [InlineData("950000000000")] // longer than a TimeSpan holds
    [InlineData("99999999999999999999h")]
    public void What_is_no_duration_does_not_parse(string? text)
    {
        Assert.False(MutantBudget.TryParseDuration(text, out TimeSpan duration));
        Assert.Equal(TimeSpan.Zero, duration);
    }

    [Theory]
    [InlineData(0, "0s")]
    [InlineData(5_000, "5s")]
    [InlineData(5_020, "5.02s")]
    [InlineData(20, "0.02s")]
    [InlineData(3_600_000, "1h")]
    [InlineData(86_400_000, "24h")]
    public void Durations_format_without_empty_parts(int milliseconds, string text) =>
        Assert.Equal(text, MutantBudget.FormatDuration(TimeSpan.FromMilliseconds(milliseconds)));

    [Fact]
    public async Task A_runner_that_breaks_ends_the_run()
    {
        var runner = new Runner(new CoverageResult([T("a", 1, 1, 2)], [])) { Run = _ => throw new InvalidDataException("broken") };

        (await Should.ThrowAsync<InvalidDataException>(() => Run([M(1), M(2)], runner, new SchedulerOptions { Concurrency = 1 }))).Message.ShouldBe("broken");
    }
}
