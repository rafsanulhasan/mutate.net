using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

/// <summary>Survivors in code where threads meet are tested once more, with pauses at the mutant (docs/racing-tests.md).</summary>
public sealed class PausedLookTests : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<Call> _paused = new();
    private readonly ResultCache _cache = ResultCache.Empty();

    public void Dispose() => _stop.Dispose();

    private sealed record Call(int Mutant, string Tests, int HitLimit, bool Original);

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static Mutant M(int id, bool threads = true, string mutator = "eq.ne-to-eq") => new()
    {
        Id = id,
        Key = MutantKeyBuilder.Create().Append(id).Build(),
        MutatorId = mutator,
        Description = "!= to ==",
        FilePath = "Account.cs",
        Location = default,
        OriginalText = "a != b",
        ReplacementText = "a == b",
        UsesThreads = threads,
    };

    private static TestCoverage T(string id, params int[] mutants) =>
        new(id, "Name." + id, Passed: true, Ms(10), mutants, "f-" + id) { HitCounts = [.. mutants.Select(_ => 10)] };

    private static readonly MutantRunResult s_survived = new(MutantStatus.Survived, null, Ms(1));

    private static MutantRunResult Killed(string test) => new(MutantStatus.Killed, test, Ms(1));

    private ITestRunner Runner(TestCoverage[] tests, Func<Call, MutantRunResult> paused, Func<int, MutantRunResult>? plain = null, bool canPause = true)
    {
        ITestRunner runner = Substitute.For<ITestRunner>();
        runner.RunCoveragePassAsync(Arg.Any<CancellationToken>()).Returns(new CoverageResult(tests, []));
        runner.FindDoubtfulVerdictsAsync(Arg.Any<CancellationToken>()).Returns([]);
        runner.UncheckedVerdicts.Returns([]);
        runner.CanPause.Returns(canPause);
        runner.RunMutantAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(c => plain?.Invoke(c.ArgAt<int>(0)) ?? s_survived);
        runner.RunWithPausesAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var call = new Call(c.ArgAt<int>(0), string.Join(',', c.Arg<IReadOnlyList<string>>()), c.ArgAt<int>(3), c.Arg<bool>());
            _paused.Enqueue(call);
            return paused(call);
        });
        return runner;
    }

    private async Task<SchedulerResult> RunAsync(Mutant[] mutants, ITestRunner runner, SchedulerOptions? options = null, IProgress<SchedulerProgress>? progress = null)
    {
        SchedulerResult? result = null;
        await Should.NotThrowAsync(async () => result = await MutantScheduler.RunAsync(mutants, runner, options ?? new SchedulerOptions { Concurrency = 1, Cache = _cache }, progress, _stop.Token));
        return result!;
    }

    private bool Stored(Mutant mutant) => System.Text.Encoding.UTF8.GetString(_cache.Write([mutant])).Contains($"\"{mutant.Key}\"", StringComparison.Ordinal);

    private static MutantRunResult RacesIn(int mutant, Call call) => call.Mutant == mutant && !call.Original ? Killed("a") : s_survived;

    [Fact]
    public async Task A_mutant_that_only_fails_a_test_with_pauses_is_killed_once_it_fails_again_and_the_original_code_passes_three_times()
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 1)], c => RacesIn(1, c)));

        Assert.Multiple(
            () => (mutant.Status, mutant.KillingTest, mutant.StatusReason).ShouldBe((MutantStatus.Killed, "Name.a", PausedLook.Reason)),
            () => _paused.ShouldBe([new Call(1, "a", 1000, false), new Call(1, "a", 1000, false), new Call(1, "a", 0, true), new Call(1, "a", 0, true), new Call(1, "a", 0, true)]),
            // Its first run, and the five with pauses.
            () => mutant.TestMilliseconds!.Value.ShouldBe(6, 0.001),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_test_that_fails_with_the_original_code_too_proves_nothing(int failsAt)
    {
        Mutant mutant = M(1);
        int original = 0;

        await RunAsync([mutant], Runner([T("a", 1)], c => !c.Original || ++original == failsAt ? Killed("a") : s_survived));

        Assert.Multiple(
            () => (mutant.Status, mutant.KillingTest, mutant.StatusReason).ShouldBe((MutantStatus.Survived, null, null)),
            () => _paused.Count.ShouldBe(2 + failsAt),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Fact]
    public async Task A_test_that_fails_only_once_proves_nothing()
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 1)], c => _paused.Count == 1 ? RacesIn(1, c) : s_survived));

        Assert.Multiple(
            () => (mutant.Status, mutant.KillingTest, mutant.StatusReason).ShouldBe((MutantStatus.Survived, null, null)),
            () => _paused.Count.ShouldBe(2),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Theory]
    [InlineData(MutantStatus.Survived)]
    [InlineData(MutantStatus.Timeout)]
    [InlineData(MutantStatus.HitLimit)]
    [InlineData(MutantStatus.RuntimeError)]
    public async Task Anything_but_a_failed_test_leaves_a_survivor(MutantStatus status)
    {
        Mutant mutant = M(1);

        await RunAsync([mutant], Runner([T("a", 1)], _ => new MutantRunResult(status, null, Ms(1), "Some reason.")));

        Assert.Multiple(
            () => (mutant.Status, mutant.StatusReason).ShouldBe((MutantStatus.Survived, null)),
            () => _paused.Count.ShouldBe(1),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Fact]
    public async Task Only_survivors_in_code_with_threads_get_the_look()
    {
        Mutant[] mutants = [M(1), M(2, threads: false), M(3), M(4)];
        var reports = new List<(int? Pausing, int? Last)>();
        IProgress<SchedulerProgress> progress = Substitute.For<IProgress<SchedulerProgress>>();
        progress.When(p => p.Report(Arg.Any<SchedulerProgress>())).Do(c => reports.Add((c.Arg<SchedulerProgress>().Pausing, c.Arg<SchedulerProgress>().Last?.Id)));
        var timings = new RunTimings();

        await RunAsync(mutants, Runner([T("a", 1, 2, 3, 4)], c => RacesIn(3, c), id => id == 1 ? Killed("a") : s_survived), new SchedulerOptions { Concurrency = 1, Cache = _cache, Timings = timings }, progress);

        Assert.Multiple(
            () => mutants.Select(m => m.Status).ShouldBe([MutantStatus.Killed, MutantStatus.Survived, MutantStatus.Killed, MutantStatus.Survived]),
            () => mutants[0].StatusReason.ShouldBeNull(),
            () => _paused.Select(c => c.Mutant).Distinct().Order().ShouldBe([3, 4]),
            () => reports.Where(r => r.Pausing is not null).ShouldBe([(2, null), (2, 3)]),
            () => timings["paused look"]!.Count.ShouldBe(2));
    }

    [Theory]
    [InlineData("property.parallel.check-then-act")]
    [InlineData("property.performance.slow-down")]
    [InlineData("parallel.one-at-a-time")]
    [InlineData("async.configure-await-capture")]
    public async Task A_mutant_that_settles_its_timing_itself_needs_no_pauses(string mutator)
    {
        Mutant mutant = M(1, mutator: mutator);

        await RunAsync([mutant], Runner([T("a", 1)], c => RacesIn(1, c)));

        Assert.Multiple(
            () => mutant.Status.ShouldBe(MutantStatus.Survived),
            () => _paused.ShouldBeEmpty(),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Fact]
    public async Task A_runner_that_cannot_pause_is_not_asked()
    {
        Mutant mutant = M(1);
        var timings = new RunTimings();

        await RunAsync([mutant], Runner([T("a", 1)], c => RacesIn(1, c), canPause: false), new SchedulerOptions { Concurrency = 1, Cache = _cache, Timings = timings });

        Assert.Multiple(
            () => mutant.Status.ShouldBe(MutantStatus.Survived),
            () => _paused.ShouldBeEmpty(),
            () => timings["paused look"].ShouldBeNull(),
            () => Stored(mutant).ShouldBeTrue());
    }

    [Fact]
    public async Task A_runner_says_by_itself_that_it_cannot_pause()
    {
        ITestRunner runner = new Plain();

        runner.CanPause.ShouldBeFalse();
        (await runner.RunWithPausesAsync(1, ["a"], Ms(1), 0, original: false, TestContext.Current.CancellationToken)).Status.ShouldBe(MutantStatus.Survived);
    }

    private sealed class Plain : ITestRunner
    {
        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_run_that_is_stopped_before_the_look_saves_no_survivor()
    {
        Mutant first = M(1), second = M(2);

        await RunAsync([first, second], Runner([T("a", 1, 2)], c =>
        {
            _stop.Cancel();
            return RacesIn(c.Mutant, c);
        }));

        Assert.Multiple(
            () => _paused.Select(c => c.Mutant).Distinct().Count().ShouldBe(1),
            () => first.StatusReason.ShouldNotBe(PausedLook.Reason),
            () => Stored(first).ShouldBeFalse(),
            () => Stored(second).ShouldBeFalse());
    }

    [Fact]
    public async Task A_later_run_reuses_the_kill_with_its_reason()
    {
        TestCoverage[] tests = [T("a", 1, 2)];
        await RunAsync([M(1), M(2)], Runner(tests, c => RacesIn(1, c)));
        _paused.Clear();
        Mutant again = M(1), survivor = M(2);

        await RunAsync([again, survivor], Runner(tests, c => RacesIn(1, c)));

        Assert.Multiple(
            () => (again.Reused, again.Status, again.KillingTest, again.StatusReason).ShouldBe((true, MutantStatus.Killed, "Name.a", PausedLook.Reason)),
            () => (survivor.Reused, survivor.Status, survivor.StatusReason).ShouldBe((true, MutantStatus.Survived, null)),
            () => _paused.ShouldBeEmpty());
    }

    [Fact]
    public async Task The_audit_looks_at_such_a_kill_with_pauses_again()
    {
        Mutant mutant = M(1);

        SchedulerResult result = await RunAsync([mutant], Runner([T("a", 1), T("b")], c => RacesIn(1, c)), new SchedulerOptions { Concurrency = 1, AuditPercent = 100 });

        Assert.Multiple(
            () => result.Audit!.Findings.ShouldBeEmpty(),
            () => result.Audit!.Mutants.ShouldHaveSingleItem().Outcome.ShouldBe(AuditOutcome.Agrees),
            () => _paused.Last().Tests.ShouldBe("a,b"));
    }
}
