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
        var meter = new CoreMeter(MachineLoad.BusyTime);
        long until = Environment.TickCount64 + 200;
        while (Environment.TickCount64 < until)
        {
            Thread.SpinWait(1000);
        }

        // One core was busy for all of it.
        Assert.InRange(meter.Next()!.Value, 0.5 / Environment.ProcessorCount, 1);
        MachineLoad.MemoryIsShort();
    }
}
