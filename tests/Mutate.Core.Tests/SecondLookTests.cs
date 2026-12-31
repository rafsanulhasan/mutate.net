using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

/// <summary>What a run makes of the mutants that a limit stopped (docs/loop-detection.md).</summary>
public sealed class SecondLookTests : IDisposable
{
    private const string Confirmed = " A second look with higher limits confirmed it.";

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<Call> _calls = new();
    private readonly ResultCache _cache = ResultCache.Empty();

    public void Dispose() => _stop.Dispose();

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static Mutant M(int id, string mutator = "arith.plus-to-minus") => new()
    {
        Id = id,
        Key = MutantKeyBuilder.Create().Append(id).Build(),
        MutatorId = mutator,
        Description = "+ to -",
        FilePath = "Account.cs",
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
    };

    private static TestCoverage T(string id, double ms, params int[] mutants) =>
        new(id, "Name." + id, Passed: true, Ms(ms), mutants, "f-" + id) { HitCounts = [.. mutants.Select(_ => 10)] };

    private static readonly MutantRunResult s_survived = new(MutantStatus.Survived, null, Ms(1));

    private static readonly MutantRunResult s_timeout = new(MutantStatus.Timeout, null, Ms(1), "Too slow.");

    private static readonly MutantRunResult s_loop = new(MutantStatus.HitLimit, null, Ms(1), "Loops.");

    private static MutantRunResult Killed(string test) => new(MutantStatus.Killed, test, Ms(1));

    private sealed record Call(int Mutant, string Tests, TimeSpan Timeout, bool FreshHost, int HitLimit, bool Look);

    private Call[] Looks => [.. _calls.Where(c => c.Look)];

    private ITestRunner Runner(TestCoverage[] tests, Func<Call, MutantRunResult> answer, params int[] doubtful)
    {
        ITestRunner runner = Substitute.For<ITestRunner>();
        runner.RunCoveragePassAsync(Arg.Any<CancellationToken>()).Returns(new CoverageResult(tests, []));
        runner.FindDoubtfulVerdictsAsync(Arg.Any<CancellationToken>()).Returns(doubtful);
        runner.UncheckedVerdicts.Returns([]);
        runner.RunMutantAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => Answer(c, look: false));
        runner.LookAgainAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => Answer(c, look: true));
        return runner;

        MutantRunResult Answer(NSubstitute.Core.CallInfo info, bool look)
        {
            var call = new Call(info.ArgAt<int>(0), string.Join(',', info.Arg<IReadOnlyList<string>>()), info.Arg<TimeSpan>(), info.Arg<bool>(), info.ArgAt<int>(4), look);
            _calls.Enqueue(call);
            return answer(call);
        }
    }

    private async Task<SchedulerResult> RunAsync(Mutant[] mutants, ITestRunner runner, SchedulerOptions? options = null, IProgress<SchedulerProgress>? progress = null)
    {
        SchedulerResult? result = null;
        await Should.NotThrowAsync(async () => result = await MutantScheduler.RunAsync(
            mutants, runner, options ?? new SchedulerOptions { Concurrency = 1, TimeoutFactor = 2, TimeoutBase = Ms(1000), Cache = _cache }, progress, _stop.Token));
        return result!;
    }

    /// <summary>Whether the verdict is one that a later run reuses.</summary>
    private bool Stored(Mutant mutant) => System.Text.Encoding.UTF8.GetString(_cache.Write([mutant])).Contains($"\"{mutant.Key}\"", StringComparison.Ordinal);

    [Fact]
    public async Task A_loop_that_never_ends_is_confirmed_with_a_higher_limit()
    {
        Mutant mutant = M(1);

        SchedulerResult result = await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant == 1 ? s_loop : s_survived));

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason, mutant.StoppedBy).ShouldBe((MutantStatus.HitLimit, "Loops." + Confirmed, "hit limit")),
            // 10 hits: at least 1,000 the first time. 100 ms x 2 + 1 s both times, since the clock did not stop it.
            () => _calls.Where(c => c.Mutant == 1).ShouldBe([new Call(1, "a", Ms(1200), false, 1000, false), new Call(1, "a", Ms(1200), false, 100_000, true)]),
            () => (result.SecondLook! with { Time = default }).ShouldBe(new SecondLookResult(1, 1, 0, 0, 0, default)),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Fact]
    public async Task The_mutant_that_took_longest_has_its_second_look_first()
    {
        await RunAsync([M(1), M(2), M(3)], Runner([T("a", 100, 1, 2, 3)], c => c.Mutant == 0 ? s_survived : s_loop with { Duration = Ms(c.Mutant == 2 ? 900 : c.Mutant) }));

        Looks.Select(c => c.Mutant).ShouldBe([2, 3, 1]);
    }

    [Fact]
    public async Task A_loop_that_is_only_longer_survives_when_its_tests_pass()
    {
        Mutant mutant = M(1);

        SchedulerResult result = await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant == 1 && !c.Look ? s_loop : s_survived));

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason).ShouldBe((MutantStatus.Survived, "A limit stopped it at first, but with higher limits every test passed. Loops.")),
            () => (result.SecondLook! with { Time = default }).ShouldBe(new SecondLookResult(1, 0, 0, 1, 0, default)),
            () => mutant.StoppedBy.ShouldBeNull());
    }

    [Fact]
    public async Task A_loop_that_is_only_longer_is_killed_when_a_test_fails_in_the_end()
    {
        Mutant mutant = M(1);

        SchedulerResult result = await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant != 1 ? s_survived : c.Look ? Killed("a") : s_loop));

        Assert.Multiple(
            () => (mutant.Status, mutant.KillingTest, mutant.StatusReason).ShouldBe((MutantStatus.Killed, "Name.a", null)),
            () => (result.SecondLook! with { Time = default }).ShouldBe(new SecondLookResult(1, 0, 1, 0, 0, default)));
    }

    [Fact]
    public async Task A_timeout_is_confirmed_in_a_new_process_when_its_tests_end_without_the_mutant()
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant == 1 ? s_timeout : s_survived));

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason, mutant.StoppedBy).ShouldBe((MutantStatus.Timeout, "Too slow." + Confirmed, "time limit")),
            () => Looks.ShouldBe([new Call(1, "a", Ms(2400), true, 100_000, true)]),
            () => _calls.Count(c => c.Mutant == KillConfirmation.NoMutant && c.FreshHost && c.HitLimit == 0).ShouldBeGreaterThan(0),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Fact]
    public async Task A_loop_gets_no_more_than_two_seconds_beside_its_tests()
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant != 1 ? s_survived : c.Look ? s_timeout : s_loop), new SchedulerOptions { Concurrency = 1, TimeoutFactor = 2, TimeoutBase = Ms(30_000) });

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason).ShouldBe((MutantStatus.HitLimit, "Loops." + Confirmed)),
            () => Looks.Select(c => c.Timeout).ShouldBe([Ms(2200)]));
    }

    /// <summary>The clock gave the loop 2.2 s. It gets another look only when its tests alone take most of that by now.</summary>
    [Theory]
    [InlineData(1200, 1)]
    [InlineData(1201, 2)]
    public async Task A_loop_that_had_a_second_more_than_its_tests_take_now_gets_no_third_look(int baseline, int looks)
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant != 1 ? s_survived with { Duration = Ms(baseline) } : c.Look ? s_timeout : s_loop), new SchedulerOptions { Concurrency = 1, TimeoutFactor = 2, TimeoutBase = Ms(30_000) });

        Assert.Multiple(
            () => mutant.Status.ShouldBe(MutantStatus.HitLimit),
            () => Looks.Length.ShouldBe(looks));
    }

    [Theory]
    [InlineData(0, 500)]
    [InlineData(400, 1100)]
    public void Slow_tests_have_more_patience(int baseline, int patience) => SchedulerOptions.LoopPatience(Ms(baseline)).ShouldBe(Ms(patience));

    [Fact]
    public async Task On_a_machine_that_has_become_slow_a_mutant_gets_three_times_what_its_tests_take_now()
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 100, 1)], c => c.Mutant != 1 ? s_survived with { Duration = Ms(2000) } : c.Timeout > Ms(5000) ? s_survived : s_timeout));

        Assert.Multiple(
            () => mutant.Status.ShouldBe(MutantStatus.Survived),
            () => Looks.Select(c => c.Timeout).ShouldBe([Ms(2400), Ms(7000)]),
            () => _calls.ShouldContain(c => c.Mutant != 1 && c.Timeout == TimeSpan.FromSeconds(30), "a busy machine is no sign that the tests hang"));
    }

    [Theory]
    [InlineData(MutantStatus.Timeout, "Too slow. Its tests do not pass in time without the mutant either.")]
    [InlineData(MutantStatus.RuntimeError, "Too slow. The test process failed in the second look. Out of handles.")]
    public async Task Without_a_clear_answer_the_mutant_is_unconfirmed_and_not_stored(MutantStatus again, string reason)
    {
        Mutant mutant = M(1);

        // Without the mutant the tests pass when the run checks each one, and the clock runs out when they are timed once more.
        int without = 0;
        SchedulerResult result = await RunAsync([mutant], Runner([T("a", 100, 1), T("b", 1, 1)], c =>
            c.Look ? new MutantRunResult(again, null, Ms(1), "Out of handles.") : c.Mutant == 1 || ++without > 1 ? s_timeout : s_survived));

        Assert.Multiple(
            () => mutant.Status.ShouldBe(MutantStatus.Unconfirmed),
            () => mutant.StatusReason.ShouldBe(reason),
            () => (result.SecondLook! with { Time = default }).ShouldBe(new SecondLookResult(1, 0, 0, 0, 1, default)),
            () => MutationScore.From([mutant]).Score.ShouldBeNull(),
            () => Stored(mutant).ShouldBeFalse());
    }

    [Fact]
    public async Task A_test_that_hangs_without_the_mutant_too_proves_nothing()
    {
        // "hangs" never ends now, with or without a mutant. 1: another test kills it. 2: only "hangs" reaches it. 3: its other test passes.
        Mutant[] mutants = [M(1), M(2), M(3)];

        SchedulerResult result = await RunAsync(mutants, Runner([T("hangs", 1, 1, 2, 3), T("a", 2, 1, 3)], c =>
            c.Tests.Contains("hangs", StringComparison.Ordinal) ? s_timeout : c.Mutant == 1 ? Killed("a") : s_survived));

        Assert.Multiple(
            () => mutants.Select(m => m.Status).ShouldBe([MutantStatus.Killed, MutantStatus.Unconfirmed, MutantStatus.Unconfirmed]),
            () => (result.SecondLook! with { Time = default }).ShouldBe(new SecondLookResult(3, 0, 1, 0, 2, default)));
    }

    [Fact]
    public async Task A_stop_counts_only_with_the_tests_that_pass_without_the_mutant()
    {
        // "flaky" fails without the mutant, and is what the second look names.
        Mutant[] mutants = [M(1), M(2)];

        await RunAsync(mutants, Runner([T("flaky", 1, 1, 2), T("a", 2, 1)], c =>
            c.Mutant != KillConfirmation.NoMutant && !c.Look ? s_loop
            : c.Tests.Contains("flaky", StringComparison.Ordinal) ? Killed("flaky")
            : c.Mutant == 1 ? s_loop : s_survived));

        Assert.Multiple(
            () => mutants[0].Status.ShouldBe(MutantStatus.HitLimit),
            () => (mutants[1].Status, mutants[1].StatusReason).ShouldBe((MutantStatus.Unconfirmed, "Loops. Name.flaky fails or does not end without the mutant either, and no other test finds it.")));
    }

    [Theory]
    [InlineData("fast", MutantStatus.HitLimit, "fast")]
    [InlineData("slow", MutantStatus.HitLimit, "fast slow")]
    [InlineData("none", MutantStatus.Survived, "fast slow")]
    public async Task The_fast_tests_go_first_and_the_slow_ones_only_when_they_pass(string loops, MutantStatus expected, string looks)
    {
        Mutant mutant = M(1);
        ITestRunner runner = Runner([], c => c.Mutant == 1 && (!c.Look || c.Tests == loops) ? s_loop : s_survived);
        runner.RunCoveragePassAsync(Arg.Any<CancellationToken>()).Returns(new CoverageResult([T("fast", 1, 1), T("slow", 5000, 1)], []) { RunOverhead = Ms(10) });

        await RunAsync([mutant], runner);

        Assert.Multiple(
            () => mutant.Status.ShouldBe(expected),
            () => string.Join(' ', Looks.Select(c => c.Tests)).ShouldBe(looks),
            () => Looks[0].Timeout.ShouldBe(Ms(1022)));
    }

    [Theory]
    [InlineData("async.configure-await-true", MutantStatus.Timeout, MutantStatus.Survived)]
    [InlineData("async.configure-await-true", MutantStatus.HitLimit, MutantStatus.HitLimit)]
    [InlineData("async.remove-await", MutantStatus.Timeout, MutantStatus.Timeout)]
    public async Task A_ConfigureAwait_mutant_that_only_waits_forever_survives(string mutator, MutantStatus stop, MutantStatus expected)
    {
        Mutant mutant = M(1, mutator);

        await RunAsync([mutant], Runner([T("a", 1, 1)], c => c.Mutant == 1 ? new MutantRunResult(stop, null, Ms(1), "Stopped.") : s_survived));

        Assert.Multiple(
            () => mutant.Status.ShouldBe(expected),
            () => (mutant.StatusReason == "Its tests only wait forever; none checks where the code goes on after the await.").ShouldBe(expected == MutantStatus.Survived));
    }

    [Fact]
    public async Task A_run_out_of_time_leaves_stopped_mutants_unconfirmed()
    {
        Mutant mutant = M(1);
        var clock = new Clock();
        ITestRunner runner = Runner([T("a", 1, 1)], _ =>
        {
            clock.Now += TimeSpan.TicksPerMinute;
            return s_loop;
        });

        await RunAsync([mutant], runner, new SchedulerOptions { Concurrency = 1, TimeBudget = TimeSpan.FromMinutes(1), Clock = clock, Cache = _cache });

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason).ShouldBe((MutantStatus.Unconfirmed, "Loops. The --time-budget of 1m ran out before a second look.")),
            () => (Looks.Length, _calls.Count).ShouldBe((0, 1)),
            () => Stored(mutant).ShouldBeFalse());
    }

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; } = TimeSpan.TicksPerDay;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now;
    }

    [Fact]
    public async Task A_run_that_is_stopped_in_the_second_look_leaves_the_mutant_unconfirmed()
    {
        Mutant mutant = M(1);
        var clock = new Clock();

        await RunAsync([mutant], Runner([T("a", 1, 1)], c =>
        {
            if (c.Look)
            {
                // Later than a moment after the first verdict: that one stands.
                clock.Now += TimeSpan.TicksPerMinute;
                _stop.Cancel();
            }

            return s_loop;
        }), new SchedulerOptions { Concurrency = 1, Clock = clock, Cache = _cache });

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason).ShouldBe((MutantStatus.Unconfirmed, "Loops. The run ended before a second look.")),
            () => Stored(mutant).ShouldBeFalse());
    }

    [Fact]
    public async Task A_mutant_tested_again_because_its_verdict_was_in_doubt_gets_its_second_look_too()
    {
        Mutant[] mutants = [M(1), M(2)];
        int times = 0;

        SchedulerResult result = await RunAsync(mutants, Runner(
            [T("a", 1, 1, 2)],
            c => c.Mutant switch { 1 when c.Look || ++times == 2 => s_loop, 2 => s_loop, _ => s_survived },
            doubtful: 1));

        Assert.Multiple(
            () => mutants.Select(m => m.Status).ShouldBe([MutantStatus.HitLimit, MutantStatus.HitLimit]),
            () => result.SecondLook!.Looked.ShouldBe(2),
            () => Looks.Select(c => c.Mutant).ShouldBe([2, 1]));
    }

    [Theory]
    [InlineData(null, 62_000)]
    [InlineData(5000, 12_000)]
    public async Task Tests_that_need_long_on_a_busy_machine_can_get_less_in_the_second_look(int? secondLookBase, double limit)
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 500, 1)], c => c.Mutant == 1 ? s_timeout : s_survived), new SchedulerOptions
        {
            Concurrency = 1,
            TimeoutFactor = 2,
            TimeoutBase = TimeSpan.FromSeconds(30),
            SecondLookBase = secondLookBase is { } ms ? Ms(ms) : null,
        });

        Assert.Multiple(
            () => _calls.First(c => c.Mutant == 1).Timeout.ShouldBe(Ms(31_000)),
            () => Looks.Select(c => c.Timeout).ShouldBe([Ms(limit)]),
            () => mutant.Status.ShouldBe(MutantStatus.Timeout));
    }

    [Fact]
    public async Task Progress_tells_how_many_mutants_get_a_second_look()
    {
        var reports = new List<SchedulerProgress>();
        IProgress<SchedulerProgress> progress = Substitute.For<IProgress<SchedulerProgress>>();
        progress.When(p => p.Report(Arg.Any<SchedulerProgress>())).Do(c => reports.Add(c.Arg<SchedulerProgress>()));

        await RunAsync([M(1), M(2), M(3)], Runner([T("a", 1, 1, 2, 3)], c => c.Mutant is 1 or 2 ? s_loop : s_survived), progress: progress);

        reports.Where(r => r.SecondLook is not null).Select(r => (r.SecondLook, r.LookedAgain, r.Last?.Id))
            .ShouldBe([(2, null, null), (2, 1, null), (2, 2, null), (2, null, 1), (2, null, 2)]);
    }

    [Fact]
    public async Task Without_a_stop_there_is_no_second_look()
    {
        SchedulerResult result = await RunAsync([M(1)], Runner([T("a", 1, 1)], _ => s_survived));

        Assert.Multiple(() => result.SecondLook.ShouldBeNull(), () => _calls.Count.ShouldBe(1));
    }

    [Fact]
    public async Task What_goes_wrong_in_the_second_look_ends_the_run() =>
        (await Should.ThrowAsync<InvalidOperationException>(() => MutantScheduler.RunAsync(
            [M(1)], Runner([T("a", 1, 1)], c => c.Look ? throw new InvalidOperationException("broken") : c.Mutant == 1 ? s_loop : s_survived), new SchedulerOptions { Concurrency = 1 }, null, _stop.Token))).Message.ShouldBe("broken");

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000, 100_000)]
    [InlineData(100_000, 10_000_000)]
    [InlineData(1_000_000, 10_000_000)]
    [InlineData(2_000_000, 20_000_000)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void The_raised_hit_limit_never_asks_for_too_much(int limit, int raised) => SchedulerOptions.RaisedHitLimit(limit).ShouldBe(raised);

    [Theory]
    [InlineData(MutantStatus.Timeout, "Too slow.", "time limit")]
    [InlineData(MutantStatus.HitLimit, null, "hit limit")]
    [InlineData(MutantStatus.HitLimit, "Stopped: " + MutantRunResult.EndlessLoopReason, "loop watch")]
    [InlineData(MutantStatus.HitLimit, "Stopped: " + MutantRunResult.EndlessRecursionReason, "recursion")]
    [InlineData(MutantStatus.HitLimit, "Stopped: " + MutantRunResult.LoopGuardReason, "loop guard")]
    [InlineData(MutantStatus.HitLimit, "Stopped: " + MutantRunResult.MemoryLimitReason, "memory limit")]
    [InlineData(MutantStatus.Killed, null, null)]
    [InlineData(MutantStatus.Unconfirmed, "Loops.", null)]
    public void Only_a_stopped_mutant_says_what_stopped_it(MutantStatus status, string? reason, string? expected)
    {
        Mutant mutant = M(1);
        (mutant.Status, mutant.StatusReason) = (status, reason);

        mutant.StoppedBy.ShouldBe(expected);
    }
}
