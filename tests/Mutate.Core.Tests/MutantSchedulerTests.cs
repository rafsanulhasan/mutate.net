using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

public sealed class MutantSchedulerTests
{
    private static Mutant M(int id, MutantStatus status = MutantStatus.Pending, bool once = false) => new()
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
        Status = status,
    };

    private static TestCoverage T(string id, int ms, params int[] mutants) => new(id, id, Passed: true, TimeSpan.FromMilliseconds(ms), mutants, Fingerprint: "f-" + id, SourceFile: id + ".cs");

    /// <summary>An in-memory runner: a mutant is killed by the tests listed for it, and everything is recorded.</summary>
    private sealed class FakeRunner(CoverageResult coverage, Dictionary<int, string> killers) : ITestRunner
    {
        public ConcurrentDictionary<int, (IReadOnlyList<string> Tests, TimeSpan Timeout, bool FreshHost, int HitLimit)> Calls { get; } = new();

        /// <summary>Mutants that go past any hit limit they are given (an endless loop).</summary>
        public HashSet<int> Loops { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
        {
            Calls[mutantId] = (testIds, timeout, freshHost, hitLimit);
            if (_checked)
            {
                return Task.FromResult(Doubtful[mutantId]);
            }

            if (Loops.Contains(mutantId))
            {
                return Task.FromResult(hitLimit > 0
                    ? new MutantRunResult(MutantStatus.HitLimit, null, TimeSpan.FromMilliseconds(3), MutantRunResult.HitLimitReason(hitLimit))
                    : new MutantRunResult(MutantStatus.Timeout, null, timeout));
            }

            return Task.FromResult(killers.TryGetValue(mutantId, out string? killer) && testIds.Contains(killer)
                ? new MutantRunResult(MutantStatus.Killed, killer, TimeSpan.FromMilliseconds(3))
                : new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3)));
        }

        /// <summary>Mutants the runner takes back once all have run, and what they turn out to be.</summary>
        public Dictionary<int, MutantRunResult> Doubtful { get; } = [];

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken)
        {
            _checked = true;
            return Task.FromResult<IReadOnlyCollection<int>>([.. Doubtful.Keys]);
        }

        private bool _checked;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Mutants_that_depend_on_process_state_run_in_a_fresh_host()
    {
        // 1: fills state the process keeps. 2: covered by a test that passes only once per process. 3: neither.
        Mutant[] mutants = [M(1), M(2), M(3)];
        var coverage = new CoverageResult([T("a", 1, 1, 3), T("b", 2, 2) with { Repeatable = false }], []) { ProcessStateMutantIds = [1] };
        var runner = new FakeRunner(coverage, new() { [1] = "b" });

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        // Which test reached it first is chance, so it gets every test.
        Assert.Equal(["a", "b"], runner.Calls[1].Tests);
        Assert.Equal(["b"], runner.Calls[2].Tests);
        Assert.Equal([true, true, false], new[] { 1, 2, 3 }.Select(id => runner.Calls[id].FreshHost));
        Assert.Equal(MutantStatus.Killed, mutants[0].Status);
    }

    [Fact]
    public async Task A_mutant_that_only_a_new_process_shows_gets_its_own_tests_in_a_fresh_host()
    {
        Mutant template = M(1);
        var mutant = new Mutant
        {
            Id = 1,
            Key = template.Key,
            MutatorId = template.MutatorId,
            Description = template.Description,
            FilePath = template.FilePath,
            Location = template.Location,
            OriginalText = template.OriginalText,
            ReplacementText = template.ReplacementText,
            NeedsFreshHost = true,
        };
        var runner = new FakeRunner(new CoverageResult([T("a", 1, 1), T("b", 2)], []), []);

        await MutantScheduler.RunAsync([mutant], runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal((true, false), (runner.Calls[1].FreshHost, mutant.Static));
        Assert.Equal(["a"], runner.Calls[1].Tests);
    }

    [Fact]
    public async Task A_static_mutant_whose_readers_are_recorded_gets_only_their_tests_in_a_fresh_host()
    {
        // 1 and 2: static. 3: recorded, but what reads it changed from one run to the next. 4: nobody reads it.
        Mutant[] mutants = [M(1, once: true), M(2, once: true), M(3, once: true), M(4, once: true)];
        foreach (Mutant mutant in mutants[1..])
        {
            mutant.CoveredByReads = true;
        }

        var coverage = new CoverageResult([T("a", 1, 1, 2, 3), T("b", 2)], []) { ProcessStateMutantIds = [3] };
        var runner = new FakeRunner(coverage, []);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b"], runner.Calls[1].Tests);
        Assert.Equal(["a"], runner.Calls[2].Tests);
        Assert.Equal(["a", "b"], runner.Calls[3].Tests);
        Assert.All(runner.Calls.Values, c => Assert.True(c.FreshHost));
        Assert.Equal(MutantStatus.NoCoverage, mutants[3].Status);
    }

    [Fact]
    public async Task A_verdict_the_runner_doubts_is_replaced_by_a_second_run()
    {
        Mutant[] mutants = [M(1), M(2)];
        var coverage = new CoverageResult([T("a", 1, 1, 2)], []);
        var runner = new FakeRunner(coverage, new() { [1] = "a", [2] = "a" });
        runner.Doubtful[2] = new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(1));

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal([MutantStatus.Killed, MutantStatus.Survived], mutants.Select(m => m.Status));
        Assert.Null(mutants[1].KillingTest);
        Assert.Equal(2, result.Tested);
    }

    [Fact]
    public async Task Each_mutant_runs_only_its_covering_tests_fastest_first()
    {
        Mutant[] mutants = [M(1), M(2), M(3)];
        var coverage = new CoverageResult([T("slow", 200, 1), T("fast", 10, 1, 2)], []);
        var runner = new FakeRunner(coverage, new() { [1] = "slow" });

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(["fast", "slow"], runner.Calls[1].Tests);
        Assert.Equal(["fast"], runner.Calls[2].Tests);
        Assert.False(runner.Calls.ContainsKey(3));
        Assert.Equal((MutantStatus.Killed, "slow"), (mutants[0].Status, mutants[0].KillingTest));
        Assert.Equal(MutantStatus.Survived, mutants[1].Status);
        Assert.Equal(MutantStatus.NoCoverage, mutants[2].Status);
        Assert.Equal([2, 1, 0], mutants.Select(m => m.CoveringTests!.Value));
        Assert.Equal(2, result.Tested);
    }

    [Fact]
    public async Task Static_mutants_run_every_test()
    {
        Mutant[] mutants = [M(1)];
        var coverage = new CoverageResult([T("a", 10), T("b", 20)], StaticMutantIds: [1]);
        var runner = new FakeRunner(coverage, []);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b"], runner.Calls[1].Tests);
    }

    [Fact]
    public async Task The_time_limit_scales_with_the_covering_tests_baseline()
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([T("a", 100, 1), T("b", 300, 1)], []), []);
        var options = new SchedulerOptions { TimeoutFactor = 2, TimeoutBase = TimeSpan.FromSeconds(1) };

        await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromMilliseconds(1800), runner.Calls[1].Timeout);
    }

    [Fact]
    public async Task The_time_limit_includes_the_runners_fixed_cost_per_request()
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([T("a", 100, 1)], []) { RunOverhead = TimeSpan.FromMilliseconds(400) }, []);
        var options = new SchedulerOptions { TimeoutFactor = 2, TimeoutBase = TimeSpan.FromSeconds(1) };

        await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        // (100 + 400) * 2 + 1000: a suite that finds every test again per request is not cut short.
        Assert.Equal(TimeSpan.FromMilliseconds(2000), runner.Calls[1].Timeout);
    }

    [Fact]
    public async Task A_filter_that_leaves_no_test_is_an_error_not_a_run_without_tests()
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([], []) { Discovered = 42 }, []);

        NoTestsSelectedException ex = await Assert.ThrowsAsync<NoTestsSelectedException>(() =>
            MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken));

        Assert.Equal(42, ex.Discovered);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task Progress_starts_when_the_mutants_start_and_counts_every_mutant()
    {
        Mutant[] mutants = [M(1), M(2), M(3)];
        var runner = new FakeRunner(new CoverageResult([T("a", 10, 1, 2, 3)], []), []);
        var reports = new ConcurrentQueue<SchedulerProgress>();

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), new InlineProgress(reports.Enqueue), TestContext.Current.CancellationToken);

        SchedulerProgress[] all = [.. reports];
        Assert.Equal(4, all.Length);
        Assert.Equal((0, 3), (all[0].Done, all[0].Total));
        Assert.Null(all[0].Last);
        Assert.Equal([1, 2, 3], all.Skip(1).Select(p => p.Done).Order());
    }

    private sealed class InlineProgress(Action<SchedulerProgress> report) : IProgress<SchedulerProgress>
    {
        public void Report(SchedulerProgress value) => report(value);
    }

    [Fact]
    public async Task The_hit_limit_scales_with_the_hits_of_the_coverage_pass()
    {
        Mutant[] mutants = [M(1), M(2), M(3)];
        var coverage = new CoverageResult(
            [T("a", 10, 1, 2) with { HitCounts = [30, 2] }, T("b", 10, 1) with { HitCounts = [20] }],
            StaticMutantIds: [3],
            StaticHitCounts: [5]);
        var runner = new FakeRunner(coverage, []);
        var options = new SchedulerOptions { HitLimitFactor = 100, HitLimitFloor = 1000 };

        await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        // 30 + 20 hits over both tests, times 100; mutants reached less often get the floor.
        Assert.Equal(5000, runner.Calls[1].HitLimit);
        Assert.Equal(1000, runner.Calls[2].HitLimit);
        Assert.Equal(1000, runner.Calls[3].HitLimit);
    }

    [Fact]
    public async Task Without_hit_counts_or_with_a_factor_of_zero_there_is_no_hit_limit()
    {
        Mutant[] uncounted = [M(1)];
        var plain = new FakeRunner(new CoverageResult([T("a", 10, 1)], []), []);
        Mutant[] off = [M(1)];
        var counted = new FakeRunner(new CoverageResult([T("a", 10, 1) with { HitCounts = [50] }], []), []);

        await MutantScheduler.RunAsync(uncounted, plain, new SchedulerOptions(), null, TestContext.Current.CancellationToken);
        await MutantScheduler.RunAsync(off, counted, new SchedulerOptions { HitLimitFactor = 0 }, null, TestContext.Current.CancellationToken);

        Assert.Equal(0, plain.Calls[1].HitLimit);
        Assert.Equal(0, counted.Calls[1].HitLimit);
    }

    [Theory]
    [InlineData(LoopDetection.Both, 1000, 2)]
    [InlineData(LoopDetection.HitLimit, 1000, 120)]
    [InlineData(LoopDetection.Timeout, 0, 2)]
    public async Task Loop_detection_picks_the_limits_a_mutant_gets(LoopDetection mode, int hitLimit, int seconds)
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([T("a", 1000, 1) with { HitCounts = [3] }], []), []);
        var options = new SchedulerOptions { LoopDetection = mode, TimeoutFactor = 1, TimeoutBase = TimeSpan.FromSeconds(1) };

        await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        Assert.Equal((hitLimit, TimeSpan.FromSeconds(seconds)), (runner.Calls[1].HitLimit, runner.Calls[1].Timeout));
    }

    [Fact]
    public async Task With_the_hit_limit_only_a_longer_normal_time_limit_is_kept()
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([T("a", 200_000, 1) with { HitCounts = [3] }], []), []);
        var options = new SchedulerOptions { LoopDetection = LoopDetection.HitLimit, TimeoutFactor = 1, TimeoutBase = TimeSpan.FromSeconds(1) };

        await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromSeconds(201), runner.Calls[1].Timeout);
    }

    [Fact]
    public async Task With_the_hit_limit_only_a_mutant_that_cannot_be_counted_keeps_its_normal_time_limit()
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([T("a", 1000, 1)], []), []);
        var options = new SchedulerOptions { LoopDetection = LoopDetection.HitLimit, TimeoutFactor = 1, TimeoutBase = TimeSpan.FromSeconds(1) };

        await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        Assert.Equal((0, TimeSpan.FromSeconds(2)), (runner.Calls[1].HitLimit, runner.Calls[1].Timeout));
    }

    [Theory]
    [InlineData(LoopDetection.Both, MutantStatus.HitLimit)]
    [InlineData(LoopDetection.Timeout, MutantStatus.Timeout)]
    public async Task A_saved_hit_limit_is_reused_only_while_the_hit_limit_is_on(LoopDetection mode, MutantStatus expected)
    {
        ResultCache cache = ResultCache.Empty();
        CoverageResult coverage = new([T("a", 10, 1) with { HitCounts = [3], Fingerprint = "f" }], []);
        await MutantScheduler.RunAsync([M(1)], Looping(), new SchedulerOptions { Cache = cache }, null, TestContext.Current.CancellationToken);
        Mutant[] again = [M(1)];

        await MutantScheduler.RunAsync(again, Looping(), new SchedulerOptions { Cache = cache, LoopDetection = mode }, null, TestContext.Current.CancellationToken);

        Assert.Equal((expected, mode == LoopDetection.Both), (again[0].Status, again[0].Reused));

        FakeRunner Looping()
        {
            var runner = new FakeRunner(coverage, []);
            runner.Loops.Add(1);
            return runner;
        }
    }

    [Fact]
    public async Task A_mutant_stopped_by_its_hit_limit_has_its_own_status_and_says_why()
    {
        Mutant[] mutants = [M(1)];
        var runner = new FakeRunner(new CoverageResult([T("a", 10, 1) with { HitCounts = [3] }], []), []);
        runner.Loops.Add(1);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.HitLimit, mutants[0].Status);
        Assert.StartsWith("Hit limit reached", mutants[0].StatusReason, StringComparison.Ordinal);
        Assert.Contains("1000", mutants[0].StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_huge_hit_count_caps_the_limit()
    {
        Assert.Equal(int.MaxValue, MutantScheduler.HitLimit(long.MaxValue / 2, new SchedulerOptions()));
        Assert.Equal(1000, MutantScheduler.HitLimit(0, new SchedulerOptions()));
    }

    [Fact]
    public async Task Mutants_that_are_not_pending_are_left_alone()
    {
        Mutant[] mutants = [M(1, MutantStatus.CompileError), M(2, MutantStatus.Ignored)];
        var runner = new FakeRunner(new CoverageResult([T("a", 10, 1, 2)], []), []);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Empty(runner.Calls);
        Assert.Equal([MutantStatus.CompileError, MutantStatus.Ignored], mutants.Select(m => m.Status));
    }

    [Fact]
    public async Task A_failing_baseline_stops_the_run()
    {
        Mutant[] mutants = [M(1)];
        var coverage = new CoverageResult([T("ok", 10, 1), new TestCoverage("broken", "Broken test", Passed: false, TimeSpan.Zero, [1])], []);
        var runner = new FakeRunner(coverage, []);

        BaselineFailedException error = await Assert.ThrowsAsync<BaselineFailedException>(
            () => MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken));

        Assert.Equal(["Broken test"], error.FailingTests);
        Assert.Empty(runner.Calls);
        Assert.Equal(MutantStatus.Pending, mutants[0].Status);
    }

    [Fact]
    public async Task Mutants_in_code_that_runs_once_per_process_run_every_test_in_a_fresh_host()
    {
        Mutant[] mutants = [M(1, once: true), M(2, once: true), M(3)];
        // Mutant 1 was reached by whichever test touched its type first; mutant 2 by nothing.
        var coverage = new CoverageResult([T("first", 10, 1, 3), T("other", 20, 3)], []);
        var runner = new FakeRunner(coverage, []);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Equal(["first", "other"], runner.Calls[1].Tests);
        Assert.True(runner.Calls[1].FreshHost);
        Assert.Equal(MutantStatus.NoCoverage, mutants[1].Status);
        Assert.False(runner.Calls[3].FreshHost);
    }

    [Theory]
    [InlineData(MutantStatus.Survived, true, false)]
    [InlineData(MutantStatus.Survived, false, true)]
    [InlineData(MutantStatus.Killed, true, true)]
    public async Task A_survivor_that_needs_a_new_process_is_tested_again(MutantStatus earlier, bool needsFreshHost, bool reused)
    {
        var cache = ResultCache.Empty();
        TestCoverage test = T("a", 10, 1);
        Mutant before = M(1, earlier);
        before.KillingTest = earlier == MutantStatus.Killed ? "a" : null;
        cache.Record(before, [test]);
        var mutant = new Mutant { Id = 1, Key = before.Key, MutatorId = "x", Description = "x", FilePath = "a.cs", Location = default, OriginalText = "a", ReplacementText = "b", NeedsFreshHost = needsFreshHost };

        await MutantScheduler.RunAsync([mutant], new FakeRunner(new CoverageResult([test], []), []), new SchedulerOptions { Cache = cache }, null, TestContext.Current.CancellationToken);

        Assert.Equal(reused, mutant.Reused);
    }

    [Fact]
    public async Task Cached_verdicts_are_reused_and_new_ones_recorded()
    {
        var cache = ResultCache.Empty();
        Mutant earlier = M(1, MutantStatus.Killed);
        earlier.KillingTest = "a";
        TestCoverage a = T("a", 10, 1);
        cache.Record(earlier, [a]);
        Mutant[] mutants = [M(1), M(2)];
        // Same key (default) for both: give mutant 2 a different one so only mutant 1 hits the cache.
        mutants[1] = new Mutant { Id = 2, Key = new MutantKey(2), MutatorId = "x", Description = "x", FilePath = "a.cs", Location = default, OriginalText = "a", ReplacementText = "b" };
        var runner = new FakeRunner(new CoverageResult([a, T("b", 20, 2)], []), new() { [2] = "b" });

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Cache = cache }, null, TestContext.Current.CancellationToken);

        Assert.False(runner.Calls.ContainsKey(1));
        Assert.True(mutants[0].Reused);
        Assert.Equal((MutantStatus.Killed, "a"), (mutants[0].Status, mutants[0].KillingTest));
        Assert.Equal((1, 1), (result.Reused, result.Tested));
        Assert.True(cache.TryReuse(mutants[1], [T("b", 20, 2)], out MutantStatus status, out _));
        Assert.Equal(MutantStatus.Killed, status);
    }

    [Fact]
    public async Task Out_of_scope_mutants_are_ignored_unless_a_cached_verdict_applies()
    {
        Mutant inScope = M(1);
        Mutant outOfScope = new() { Id = 2, Key = new MutantKey(2), MutatorId = "x", Description = "x", FilePath = "old.cs", Location = default, OriginalText = "a", ReplacementText = "b" };
        Mutant uncovered = new() { Id = 3, Key = new MutantKey(3), MutatorId = "x", Description = "x", FilePath = "old.cs", Location = default, OriginalText = "a", ReplacementText = "b" };
        var runner = new FakeRunner(new CoverageResult([T("t", 10, 1, 2)], []), []);
        var options = new SchedulerOptions { InScope = (m, _) => m.FilePath == "a.cs", OutOfScopeReason = "unchanged" };

        SchedulerResult result = await MutantScheduler.RunAsync([inScope, outOfScope, uncovered], runner, options, null, TestContext.Current.CancellationToken);

        Assert.Equal([1], runner.Calls.Keys);
        Assert.Equal((MutantStatus.Ignored, "unchanged"), (outOfScope.Status, outOfScope.StatusReason));
        Assert.Equal(MutantStatus.Ignored, uncovered.Status);
        Assert.Equal(2, result.OutOfScope);
    }
}
