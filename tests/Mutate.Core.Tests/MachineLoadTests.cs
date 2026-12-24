namespace MutateNet.Core.Tests;

public sealed class MachineLoadTests
{
    /// <summary>A clock that stands still until it is moved.</summary>
    private sealed class ManualClock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    [Fact]
    public void Windows_counts_idle_time_as_kernel_time_so_it_is_taken_off()
    {
        TimeSpan? busy = MachineLoad.WindowsBusyTime((out long idle, out long kernel, out long user) =>
        {
            (idle, kernel, user) = (70_000_000, 100_000_000, 20_000_000);
            return true;
        });

        Assert.Equal(TimeSpan.FromSeconds(5), busy);
    }

    [Fact]
    public void Windows_that_does_not_tell_gives_no_busy_time() =>
        Assert.Null(MachineLoad.WindowsBusyTime((out long idle, out long kernel, out long user) =>
        {
            (idle, kernel, user) = (1, 2, 3);
            return false;
        }));

    [Fact]
    public void MacOS_counts_user_system_and_nice_time_in_hundredths()
    {
        TimeSpan? busy = MachineLoad.MacBusyTime(ticks =>
        {
            Assert.Equal(4, ticks.Length);
            (ticks[0], ticks[1], ticks[2], ticks[3]) = (400, 50, 9_000, 6);
            return 0;
        });

        Assert.Equal(TimeSpan.FromMilliseconds(4_560), busy);
    }

    [Fact]
    public void MacOS_counters_near_their_limit_add_up_without_overflow() =>
        Assert.Equal(TimeSpan.FromMilliseconds(3L * uint.MaxValue * 10), MachineLoad.MacBusyTime(ticks =>
        {
            ticks.Fill(uint.MaxValue);
            return 0;
        }));

    [Fact]
    public void MacOS_that_does_not_tell_gives_no_busy_time() => Assert.Null(MachineLoad.MacBusyTime(_ => 5));

    [Fact]
    public void Four_times_are_enough_for_the_busy_time() =>
        Assert.Equal(TimeSpan.FromMilliseconds(60), MachineLoad.ParseProcStat("cpu 1 2 3 4"));

    [Fact]
    public void An_empty_or_missing_proc_stat_gives_no_busy_time()
    {
        string file = Path.GetTempFileName();
        try
        {
            Assert.Null(MachineLoad.BusyTime(windows: false, macOS: false, file));
            File.WriteAllText(file, "cpu 1 2 3 4\ncpu0 5 6 7 8\n");
            Assert.Equal(TimeSpan.FromMilliseconds(60), MachineLoad.BusyTime(windows: false, macOS: false, file));
        }
        finally
        {
            File.Delete(file);
        }

        Assert.Null(MachineLoad.BusyTime(windows: false, macOS: false, file));
    }

    [Fact]
    public void The_call_of_another_system_gives_no_busy_time()
    {
        Assert.Equal(OperatingSystem.IsWindows(), MachineLoad.BusyTime(windows: true, macOS: false) is not null);
        Assert.Equal(OperatingSystem.IsMacOS(), MachineLoad.BusyTime(windows: false, macOS: true) is not null);
        Assert.Equal(OperatingSystem.IsLinux(), MachineLoad.BusyTime(windows: false, macOS: false) is not null);
    }

    public static bool OnWindows => OperatingSystem.IsWindows();

    public static bool OnMacOS => OperatingSystem.IsMacOS();

    public static bool OnLinux => OperatingSystem.IsLinux();

    /// <summary>The busy time the system tells grows with work, and no faster than the cores can work.</summary>
    private static void Grows_with_work()
    {
        TimeSpan? before = MachineLoad.BusyTime();
        long start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 200)
        {
            Thread.SpinWait(1000);
        }

        TimeSpan? after = MachineLoad.BusyTime();
        TimeSpan passed = TimeSpan.FromMilliseconds(Environment.TickCount64 - start);

        Assert.NotNull(before);
        Assert.NotNull(after);
        // The counters are as coarse as 1/64 s per core.
        Assert.InRange(after.Value - before.Value, TimeSpan.FromMilliseconds(50), (passed + TimeSpan.FromMilliseconds(100)) * Environment.ProcessorCount);
        // The machine has not been busy for longer than its cores exist.
        Assert.InRange(before.Value, TimeSpan.FromMilliseconds(1), TimeSpan.FromDays(3650) * Environment.ProcessorCount);
    }

    [Fact(SkipUnless = nameof(OnWindows), Skip = "Windows only")]
    public void Windows_tells_its_busy_time() => Grows_with_work();

    [Fact(SkipUnless = nameof(OnMacOS), Skip = "macOS only")]
    public void MacOS_tells_its_busy_time() => Grows_with_work();

    [Fact(SkipUnless = nameof(OnLinux), Skip = "Linux only")]
    public void Linux_tells_its_busy_time() => Grows_with_work();

    [Theory]
    [InlineData(751, 1000, true)]
    [InlineData(750, 1000, false)]
    [InlineData(1, 1000, false)]
    [InlineData(1000, 0, false)]
    public void Memory_is_over_a_limit_when_more_than_that_share_is_used(long used, long total, bool expected) =>
        Assert.Equal(expected, new MemoryUse(used, total).IsOver(0.75));

    [Fact]
    public void The_memory_there_is_is_the_most_the_runtime_tells_of()
    {
        MemoryUse memory = MachineLoad.Memory();

        // In a container the first is 75% of the limit, and the second 90% or more; elsewhere the first is all there is.
        GCMemoryInfo info = GC.GetGCMemoryInfo(GCKind.Any);
        Assert.Equal(new[] { info.TotalAvailableMemoryBytes, info.HighMemoryLoadThresholdBytes }.Max(), memory.Total);
        Assert.True(memory.IsOver(0));
    }

    [Fact]
    public void Each_look_at_the_memory_is_a_new_one()
    {
        // The runtime takes its figures when it collects.
        for (int i = 0; i < 20; i++)
        {
            int collections = GC.CollectionCount(0);
            Assert.InRange(MachineLoad.Memory().Total, 1, long.MaxValue);
            Assert.InRange(GC.CollectionCount(0), collections + 1, int.MaxValue);
        }
    }

    /// <summary>What the meter reads after the busy time and the clock went from one value to another.</summary>
    private static double? Measure(double? busyBefore, double? busyAfter, double seconds, int cores)
    {
        // The clock and the cores were running long before.
        var clock = new ManualClock { Now = TimeSpan.FromSeconds(100) };
        double? busy = busyBefore;
        var meter = new CoreMeter(() => busy is { } s ? TimeSpan.FromSeconds(s) : null, cores, clock);
        busy = busyAfter;
        clock.Now += TimeSpan.FromSeconds(seconds);
        return meter.Read();
    }

    [Theory]
    [InlineData(50, 52, 2, 4, 0.25)]
    [InlineData(50, 53, 1, 4, 0.75)]
    [InlineData(50, 50, 1, 4, 0)]
    public void The_meter_gives_the_share_of_all_cores_that_was_busy(int before, int after, int seconds, int cores, double expected) =>
        Assert.Equal(expected, Measure(before, after, seconds, cores));

    [Theory]
    [InlineData(50, 53, 1)]
    [InlineData(50, 49, 0)]
    public void The_meter_stays_between_zero_and_one(int before, int after, double expected) =>
        Assert.Equal(expected, Measure(before, after, seconds: 1, cores: 2));

    [Fact]
    public void The_meter_says_nothing_without_time_between_or_a_reading_at_both_ends()
    {
        Assert.Null(Measure(1, 2, seconds: 0, cores: 1));
        Assert.Null(Measure(1, 1, seconds: 0, cores: 1));
        Assert.Null(Measure(null, 2, seconds: 1, cores: 1));
        Assert.Null(Measure(1, null, seconds: 1, cores: 1));
    }
}
