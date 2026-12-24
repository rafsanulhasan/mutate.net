using System.Collections.Concurrent;
using MutateNet.Core;

namespace MutateNet.Core.Tests;

public sealed class AddWhenIdleTests
{
    /// <summary>Survives every mutant after a while, and records how many it was asked to run at once.</summary>
    private sealed class WaitingRunner(int mutants) : ITestRunner
    {
        private int _running;

        public ConcurrentBag<int> AtOnce { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CoverageResult([new TestCoverage("t", "t", Passed: true, TimeSpan.FromMilliseconds(1), [.. Enumerable.Range(1, mutants)])], []));

        public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            AtOnce.Add(Interlocked.Increment(ref _running));
            await Task.Delay(20, cancellationToken);
            Interlocked.Decrement(ref _running);
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(20));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Reports : IProgress<SchedulerProgress>
    {
        public ConcurrentQueue<SchedulerProgress> All { get; } = new();

        public void Report(SchedulerProgress value) => All.Enqueue(value);
    }

    private static async Task<(WaitingRunner Runner, SchedulerResult Result, SchedulerProgress[] Raises)> Run(
        TimeSpan? busyTime, bool memoryIsShort = false, int? max = 8, bool addWhenIdle = true, int mutants = 150)
    {
        Mutant[] all = [.. Enumerable.Range(1, mutants).Select(id => new Mutant
        {
            Id = id,
            Key = default,
            MutatorId = "arith.plus-to-minus",
            Description = "+ to -",
            FilePath = "a.rs",
            Location = default,
            OriginalText = "a + b",
            ReplacementText = "a - b",
        })];
        var runner = new WaitingRunner(mutants);
        var reports = new Reports();
        SchedulerResult result = await MutantScheduler.RunAsync(all, runner, new SchedulerOptions
        {
            Concurrency = 2,
            MaxConcurrency = max,
            AddWhenIdle = addWhenIdle,
            IdleCheckInterval = TimeSpan.FromMilliseconds(30),
            BusyTime = () => busyTime,
            MemoryIsShort = () => memoryIsShort,
        }, reports, TestContext.Current.CancellationToken);
        Assert.All(all, m => Assert.Equal(MutantStatus.Survived, m.Status));
        Assert.Equal(mutants, runner.AtOnce.Count);
        return (runner, result, [.. reports.All.Where(r => r.BusyCores is not null)]);
    }

    [Fact]
    public async Task Idle_cores_add_processes_step_by_step_up_to_the_maximum()
    {
        (WaitingRunner runner, SchedulerResult result, SchedulerProgress[] raises) = await Run(busyTime: TimeSpan.Zero);

        Assert.Equal([4, 8], raises.Select(r => r.Concurrency));
        Assert.All(raises, r => Assert.Equal(0, r.BusyCores));
        Assert.All(raises, r => Assert.Null(r.Last));
        Assert.Equal(8, result.Concurrency);
        Assert.InRange(runner.AtOnce.Max(), 5, 8);
    }

    [Fact]
    public async Task Nothing_is_added_when_memory_is_short_the_load_is_unknown_or_the_number_is_fixed()
    {
        foreach (Task<(WaitingRunner, SchedulerResult, SchedulerProgress[])> run in new[]
        {
            Run(TimeSpan.Zero, memoryIsShort: true, mutants: 20),
            Run(busyTime: null, mutants: 20),
            Run(TimeSpan.Zero, max: null, mutants: 20),
            Run(TimeSpan.Zero, addWhenIdle: false, mutants: 20),
        })
        {
            (WaitingRunner runner, SchedulerResult result, SchedulerProgress[] raises) = await run;
            Assert.Empty(raises);
            Assert.Equal(2, result.Concurrency);
            Assert.InRange(runner.AtOnce.Max(), 1, 2);
        }
    }

    [Fact]
    public async Task No_more_processes_than_mutants_left()
    {
        (_, SchedulerResult result, _) = await Run(TimeSpan.Zero, mutants: 5);

        Assert.InRange(result.Concurrency, 2, 5);
    }

    /// <summary>What a run of <see cref="GatedRunner"/> looks like from outside.</summary>
    private sealed class Watch
    {
        /// <summary>How often the scheduler read the cores' busy time: twice a look, before and after an interval.</summary>
        public int Looks;

        public int Running;
        public int Started;
    }

    /// <summary>Holds every mutant until the test lets it go.</summary>
    private sealed class GatedRunner(int mutants, Watch watch, Func<int, bool> release) : ITestRunner
    {
        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CoverageResult([new TestCoverage("t", "t", Passed: true, TimeSpan.FromMilliseconds(1), [.. Enumerable.Range(1, mutants)])], []));

        public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            int started = Interlocked.Increment(ref watch.Started);
            Interlocked.Increment(ref watch.Running);
            long start = Environment.TickCount64;
            while (!release(started))
            {
                Assert.True(Environment.TickCount64 - start < 10_000, "What the mutants wait for did not happen.");
                await Task.Delay(1, cancellationToken);
            }

            Interlocked.Decrement(ref watch.Running);
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Runs mutants the test lets go one by one (<paramref name="release"/>, by the order they started in), with cores
    /// that are idle while <paramref name="idle"/> says so and unknown otherwise.
    /// </summary>
    private static async Task<(SchedulerResult Result, SchedulerProgress[] Raises)> RunGated(
        Watch watch, int mutants, int concurrency, int max, Func<bool> idle, Func<int, bool> release)
    {
        Mutant[] all = [.. Enumerable.Range(1, mutants).Select(id => new Mutant
        {
            Id = id,
            Key = default,
            MutatorId = "arith.plus-to-minus",
            Description = "+ to -",
            FilePath = "a.rs",
            Location = default,
            OriginalText = "a + b",
            ReplacementText = "a - b",
        })];
        var reports = new Reports();
        SchedulerResult result = await MutantScheduler.RunAsync(all, new GatedRunner(mutants, watch, release), new SchedulerOptions
        {
            Concurrency = concurrency,
            MaxConcurrency = max,
            AddWhenIdle = true,
            IdleCheckInterval = TimeSpan.FromMilliseconds(2),
            BusyTime = () =>
            {
                Interlocked.Increment(ref watch.Looks);
                return idle() ? TimeSpan.Zero : null;
            },
            MemoryIsShort = () => false,
        }, reports, TestContext.Current.CancellationToken);
        Assert.Equal(mutants, watch.Started);
        return (result, [.. reports.All.Where(r => r.BusyCores is not null)]);
    }

    [Fact]
    public async Task Exactly_the_processes_added_start_and_the_report_counts_the_mutants_done()
    {
        var watch = new Watch();
        int most = 0;
        // Three mutants finish before the cores turn idle; then the first look sees them idle, and no later one does.
        int raisedAt = int.MaxValue;
        (SchedulerResult result, SchedulerProgress[] raises) = await RunGated(
            watch, mutants: 40, concurrency: 2, max: 16,
            idle: () =>
            {
                if (Volatile.Read(ref watch.Started) < 5)
                {
                    return false;
                }

                // Both readings of the first look that starts from here on.
                raisedAt = Math.Min(raisedAt, watch.Looks % 2 == 1 ? watch.Looks : watch.Looks + 1);
                return watch.Looks >= raisedAt && watch.Looks <= raisedAt + 1;
            },
            release: started =>
            {
                InterlockedMax(ref most, Volatile.Read(ref watch.Running));
                return started <= 3 || Volatile.Read(ref watch.Looks) - (long)Volatile.Read(ref raisedAt) > 20;
            });

        SchedulerProgress raise = Assert.Single(raises);
        Assert.Equal((3, 40, 4), (raise.Done, raise.Total, raise.Concurrency));
        Assert.Equal(4, result.Concurrency);
        Assert.Equal(4, most);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    [Fact]
    public async Task Mutants_that_are_done_do_not_count_as_left()
    {
        var watch = new Watch();
        int lastStarted = int.MaxValue;
        // 400 mutants finish at once, eight at a time; the cores turn idle when only eight are left, which all run.
        (SchedulerResult result, SchedulerProgress[] raises) = await RunGated(
            watch, mutants: 408, concurrency: 8, max: 16,
            idle: () => Volatile.Read(ref watch.Started) == 408,
            release: started =>
            {
                if (started <= 400)
                {
                    return true;
                }

                if (Volatile.Read(ref watch.Started) == 408)
                {
                    InterlockedMin(ref lastStarted, Volatile.Read(ref watch.Looks));
                }

                return Volatile.Read(ref watch.Looks) - (long)Volatile.Read(ref lastStarted) > 5;
            });

        Assert.Empty(raises);
        Assert.Equal(8, result.Concurrency);
    }

    private static void InterlockedMin(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) > value && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    [Fact]
    public async Task At_the_maximum_nobody_looks_at_the_cores_any_more()
    {
        var watch = new Watch();
        long until = 0;
        (SchedulerResult result, _) = await RunGated(
            watch, mutants: 20, concurrency: 2, max: 4, idle: () => true,
            release: _ =>
            {
                if (Volatile.Read(ref watch.Running) == 4)
                {
                    // Long enough for many more looks.
                    Interlocked.CompareExchange(ref until, Environment.TickCount64 + 100, 0);
                }

                long end = Interlocked.Read(ref until);
                return end != 0 && Environment.TickCount64 > end;
            });

        Assert.Equal(4, result.Concurrency);
        // The look that added two: a reading before and one after.
        Assert.Equal(2, watch.Looks);
    }

    [Fact]
    public async Task Nobody_looks_at_the_cores_after_the_run()
    {
        var watch = new Watch();
        await RunGated(watch, mutants: 4, concurrency: 1, max: 4, idle: () => false, release: _ => Volatile.Read(ref watch.Looks) > 2);

        int looks = Volatile.Read(ref watch.Looks);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(looks, Volatile.Read(ref watch.Looks));
    }

    [Fact]
    public async Task The_run_ends_after_the_last_look_so_no_report_follows_it()
    {
        var watch = new Watch();
        bool looking = false;
        bool looked = false;
        await RunGated(
            watch, mutants: 2, concurrency: 1, max: 4,
            idle: () =>
            {
                if (watch.Looks == 2)
                {
                    // The mutants finish while the system takes its time to answer.
                    Volatile.Write(ref looking, true);
                    Thread.Sleep(200);
                    Volatile.Write(ref looked, true);
                }

                return false;
            },
            release: _ => Volatile.Read(ref looking));

        Assert.True(Volatile.Read(ref looked));
    }

    [Theory]
    [InlineData(2, 8, 0.0, 4)]
    [InlineData(2, 8, 0.25, 4)]
    [InlineData(2, 8, 0.6, 4)]
    [InlineData(4, 8, 0.6, 7)]
    [InlineData(4, 8, 0.3, 8)]
    [InlineData(6, 8, 0.1, 8)]
    [InlineData(4, 8, 0.84, 5)]
    [InlineData(4, 8, 0.85, 4)]
    [InlineData(4, 8, 1.0, 4)]
    [InlineData(8, 4, 0.1, 8)]
    [InlineData(2, 8, null, 2)]
    public void The_next_number_fills_the_cores_and_at_most_doubles(int current, int max, double? busy, int expected) =>
        Assert.Equal(expected, MutantScheduler.WhenIdle(current, max, busy));

    [Theory]
    [InlineData("cpu  100 20 30 4000 500 6 7 8 9 10", 1710)]
    [InlineData("cpu 1 0 0", null)]
    [InlineData("cpu0 100 20 30 4000 500 6 7 8", null)]
    [InlineData("cpu 1 x 0 0 0", null)]
    [InlineData(null, null)]
    public void Busy_time_leaves_out_idle_disk_wait_and_guests(string? line, int? milliseconds) =>
        Assert.Equal(milliseconds is { } ms ? TimeSpan.FromMilliseconds(ms) : null, MachineLoad.ParseProcStat(line));

    [Fact]
    public void The_machine_tells_its_busy_time()
    {
        var meter = new CoreMeter(MachineLoad.BusyTime, Environment.ProcessorCount, TimeProvider.System);
        long until = Environment.TickCount64 + 200;
        while (Environment.TickCount64 < until)
        {
            Thread.SpinWait(1000);
        }

        // One core was busy for all of it.
        Assert.InRange(meter.Read()!.Value, 0.5 / Environment.ProcessorCount, 1);
        MachineLoad.MemoryIsShort();
    }
}
