using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

/// <summary>What is left of a run that is asked to stop, that is killed, or that runs out of memory.</summary>
public sealed class StoppedRunTests : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Clock _clock = new();
    private readonly Mutant[] _mutants = [M(1), M(2), M(3), M(4)];

    public void Dispose() => _stop.Dispose();

    private static Mutant M(int id) => new()
    {
        Id = id,
        Key = MutantKeyBuilder.Create().Append(id).Build(),
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
        Status = MutantStatus.Pending,
    };

    private static readonly MutantRunResult s_survived = new(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(1));

    private static readonly MutantRunResult s_killed = new(MutantStatus.Killed, "t", TimeSpan.FromMilliseconds(1));

    /// <summary>A clock whose timers fire when a test moves it.</summary>
    private sealed class Clock : TimeProvider
    {
        private readonly ConcurrentBag<(TimerCallback Callback, object? State, TimeSpan Period)> _timers = [];
        private long _now = TimeSpan.TicksPerDay;

        public TimeSpan[] Periods => [.. _timers.Select(t => t.Period)];

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _now);

        public void Advance(double milliseconds) => Interlocked.Add(ref _now, TimeSpan.FromMilliseconds(milliseconds).Ticks);

        public void Fire()
        {
            foreach ((TimerCallback callback, object? state, _) in _timers)
            {
                callback(state);
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timers.Add((callback, state, period));
            return Substitute.For<ITimer>();
        }
    }

    private sealed class Runner(Func<int, CancellationToken, Task<MutantRunResult>> run) : ITestRunner
    {
        public ConcurrentQueue<int> Calls { get; } = new();

        public Func<CancellationToken, Task<IReadOnlyCollection<int>>> Doubtful { get; init; } = _ => Task.FromResult<IReadOnlyCollection<int>>([]);

        public IReadOnlyCollection<int> UncheckedVerdicts { get; init; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<CoverageResult>(cancellationToken)
            : Task.FromResult(new CoverageResult([new TestCoverage("t", "Shop.Test", Passed: true, TimeSpan.FromMilliseconds(5), [1, 2, 3, 4], Fingerprint: "f")], []));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Calls.Enqueue(mutantId);
            return run(mutantId, cancellationToken);
        }

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) => Doubtful(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private async Task<SchedulerResult> RunAsync(Runner runner, SchedulerOptions? options = null)
    {
        SchedulerResult? result = null;
        await Should.NotThrowAsync(async () => result = await MutantScheduler.RunAsync(_mutants, runner, options ?? new SchedulerOptions { Concurrency = 1, Clock = _clock }, null, _stop.Token));
        return result!;
    }

    private Task Stop()
    {
        _clock.Advance(1000);
        return _stop.CancelAsync();
    }

    [Fact]
    public async Task The_verdicts_there_are_stay_and_the_others_are_marked_not_tested()
    {
        var runner = new Runner(async (id, token) =>
        {
            if (id == 3)
            {
                await Stop();
                token.ThrowIfCancellationRequested();
            }

            return id == 1 ? s_killed : s_survived;
        });
        ResultCache cache = ResultCache.Empty();

        SchedulerResult result = await RunAsync(runner, new SchedulerOptions { Concurrency = 1, Clock = _clock, Cache = cache });

        Assert.Multiple(
            () => _mutants.Select(m => m.Status).ShouldBe([MutantStatus.Killed, MutantStatus.Survived, MutantStatus.Ignored, MutantStatus.Ignored]),
            () => _mutants[3].StatusReason.ShouldBe(MutantScheduler.StoppedReason),
            () => runner.Calls.ShouldBe([1, 2, 3]),
            () => result.Stopped.ShouldBeTrue(),
            () => result.Incomplete.ShouldBeTrue(),
            () => (result.Tested, result.Untested).ShouldBe((2, 2)),
            () => result.IncompleteReason.ShouldBe("stopped with 2 not tested (2 of 4 mutants that needed a test run)."));
    }

    [Fact]
    public async Task What_a_test_process_says_after_the_stop_is_no_verdict()
    {
        // Ctrl+C ends the test process too, and that looks like a killed mutant.
        var runner = new Runner(async (id, _) =>
        {
            if (id == 2)
            {
                await Stop();
            }

            return s_killed;
        });

        await RunAsync(runner);

        _mutants.Select(m => m.Status).ShouldBe([MutantStatus.Killed, MutantStatus.Ignored, MutantStatus.Ignored, MutantStatus.Ignored]);
    }

    [Theory]
    [InlineData(199, MutantStatus.Ignored)]
    [InlineData(200, MutantStatus.Killed)]
    public async Task A_verdict_just_before_the_stop_is_not_trusted(double millisecondsBefore, MutantStatus expected)
    {
        ResultCache cache = ResultCache.Empty();
        var runner = new Runner(async (id, token) =>
        {
            if (id == 2)
            {
                _clock.Advance(millisecondsBefore);
                await _stop.CancelAsync();
                token.ThrowIfCancellationRequested();
            }

            return s_killed;
        });

        await RunAsync(runner, new SchedulerOptions { Concurrency = 1, Clock = _clock, Cache = cache });

        _mutants[0].Status.ShouldBe(expected);
    }

    [Fact]
    public async Task A_test_process_that_the_signal_ended_first_does_not_fail_the_run()
    {
        var runner = new Runner((id, _) =>
        {
            if (id == 2)
            {
                _clock.Advance(1000);
                _stop.CancelAfter(20);
                throw new InvalidOperationException("The test process ended.");
            }

            return Task.FromResult(s_killed);
        });

        SchedulerResult result = await RunAsync(runner);

        Assert.Multiple(
            () => result.Stopped.ShouldBeTrue(),
            () => _mutants[0].Status.ShouldBe(MutantStatus.Killed));
    }

    [Fact]
    public async Task A_failure_without_a_stop_is_a_failure()
    {
        var runner = new Runner((_, _) => throw new InvalidOperationException("The test process ended."));

        (await Should.ThrowAsync<InvalidOperationException>(() => MutantScheduler.RunAsync(_mutants, runner, new SchedulerOptions { Concurrency = 1 }, null, _stop.Token)))
            .Message.ShouldBe("The test process ended.");
    }

    [Fact]
    public async Task A_stop_before_the_first_mutant_throws()
    {
        await _stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => MutantScheduler.RunAsync(_mutants, new Runner((_, _) => Task.FromResult(s_killed)), new SchedulerOptions { Concurrency = 1 }, null, _stop.Token));

        _mutants.ShouldAllBe(m => m.Status == MutantStatus.Pending);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Verdicts_in_doubt_or_not_checked_in_time_are_not_kept(bool checkFails)
    {
        var runner = new Runner(async (id, token) =>
        {
            if (id == 4)
            {
                await Stop();
                token.ThrowIfCancellationRequested();
            }

            return s_killed;
        })
        {
            Doubtful = token => checkFails ? throw new OperationCanceledException(token) : Task.FromResult<IReadOnlyCollection<int>>([2]),
            UncheckedVerdicts = [1, 3],
        };

        SchedulerResult result = await RunAsync(runner);

        _mutants.Where(m => m.Status == MutantStatus.Killed).Select(m => m.Id).ShouldBe(checkFails ? [2] : [1, 3]);
        result.Untested.ShouldBe(checkFails ? 3 : 2);
    }

    [Fact]
    public async Task The_verdicts_are_saved_on_the_way()
    {
        var saves = new ConcurrentQueue<(ResultCache Cache, int[] ToCheck)>();
        using var saved = new SemaphoreSlim(0);
        var runner = new Runner(async (id, token) =>
        {
            if (id == 3)
            {
                _clock.Fire();
                (await saved.WaitAsync(TimeSpan.FromSeconds(30), token)).ShouldBeTrue();
            }

            return s_killed;
        })
        {
            UncheckedVerdicts = [2],
        };
        ResultCache cache = ResultCache.Empty();

        SchedulerResult result = await RunAsync(runner, new SchedulerOptions
        {
            Concurrency = 1,
            Clock = _clock,
            Cache = cache,
            CheckpointInterval = TimeSpan.FromSeconds(3),
            Checkpoint = (copy, toCheck, _) =>
            {
                saves.Enqueue((copy, [.. toCheck]));
                saved.Release();
                // A full disk must not end the run.
                throw new IOException("No space left on device.");
            },
        });

        (ResultCache first, int[] unchecked_) = saves.ShouldHaveSingleItem();
        Assert.Multiple(
            () => result.Stopped.ShouldBeFalse(),
            () => _clock.Periods.ShouldBe([TimeSpan.FromSeconds(3)]),
            () => unchecked_.ShouldBe([2]),
            () => first.ShouldNotBeSameAs(cache),
            () => first.Count.ShouldBe(2),
            () => cache.Count.ShouldBe(4),
            () => new SchedulerOptions().CheckpointInterval.ShouldBe(TimeSpan.FromSeconds(10)),
            () => new SchedulerOptions().StopGrace.ShouldBe(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Too_little_memory_for_one_test_process_stops_the_run_with_the_reason()
    {
        var runner = new Runner((id, _) => id == 3 ? throw new NotEnoughMemoryException("Not enough memory.") : Task.FromResult(s_killed));

        SchedulerResult result = await RunAsync(runner);

        Assert.Multiple(
            () => _mutants.Select(m => m.Status).ShouldBe([MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Ignored, MutantStatus.Ignored]),
            () => result.Stopped.ShouldBeTrue(),
            () => result.IncompleteReason.ShouldBe("Not enough memory. stopped with 2 not tested (2 of 4 mutants that needed a test run)."));
    }

    [Fact]
    public async Task Several_test_projects_tell_all_verdicts_still_to_check()
    {
        ITestRunner unit = Substitute.For<ITestRunner>();
        ITestRunner integration = Substitute.For<ITestRunner>();
        unit.UncheckedVerdicts.Returns([1, 2]);
        integration.UncheckedVerdicts.Returns([2, 3]);

        await using var both = new CompositeTestRunner([unit, integration]);

        both.UncheckedVerdicts.Order().ShouldBe([1, 2, 3]);
    }
}
