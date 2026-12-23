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
    [InlineData(701, 1000, true)]
    [InlineData(700, 1000, false)]
    [InlineData(1, 1000, false)]
    [InlineData(1000, 0, false)]
    public void Memory_is_short_over_seventy_percent_of_what_there_is(long used, long available, bool expected) =>
        Assert.Equal(expected, MachineLoad.MemoryIsShort(used, available));

    [Fact]
    public void Each_look_at_the_memory_is_a_new_one()
    {
        long last = GC.GetGCMemoryInfo(GCKind.Any).Index;
        for (int i = 0; i < 20; i++)
        {
            GCMemoryInfo memory = MachineLoad.Memory();
            Assert.InRange(memory.Index, last + 1, long.MaxValue);
            Assert.InRange(memory.TotalAvailableMemoryBytes, 1, long.MaxValue);
            last = memory.Index;
        }
    }

    [Fact]
    public void The_meter_gives_the_share_of_all_cores_since_the_last_question()
    {
        var clock = new ManualClock { Now = TimeSpan.FromSeconds(100) };
        TimeSpan? busy = TimeSpan.FromSeconds(50);
        var meter = new CoreMeter(() => busy, cores: 4, clock);

        clock.Now = TimeSpan.FromSeconds(102);
        busy = TimeSpan.FromSeconds(52);
        Assert.Equal(0.25, meter.Next());

        clock.Now = TimeSpan.FromSeconds(103);
        busy = TimeSpan.FromSeconds(55);
        Assert.Equal(0.75, meter.Next());
    }

    [Fact]
    public void The_meter_stays_between_zero_and_one()
    {
        var clock = new ManualClock();
        TimeSpan busy = TimeSpan.FromSeconds(50);
        var meter = new CoreMeter(() => busy, cores: 2, clock);

        clock.Now += TimeSpan.FromSeconds(1);
        busy += TimeSpan.FromSeconds(3);
        Assert.Equal(1, meter.Next());

        clock.Now += TimeSpan.FromSeconds(1);
        busy -= TimeSpan.FromSeconds(1);
        Assert.Equal(0, meter.Next());
    }

    [Fact]
    public void The_meter_says_nothing_without_time_between_or_a_reading_at_both_ends()
    {
        var clock = new ManualClock();
        TimeSpan? busy = TimeSpan.FromSeconds(1);
        var meter = new CoreMeter(() => busy, cores: 1, clock);

        busy = TimeSpan.FromSeconds(2);
        Assert.Null(meter.Next());

        clock.Now += TimeSpan.FromSeconds(1);
        busy = null;
        Assert.Null(meter.Next());

        clock.Now += TimeSpan.FromSeconds(1);
        busy = TimeSpan.FromSeconds(3);
        Assert.Null(meter.Next());

        clock.Now += TimeSpan.FromSeconds(2);
        busy = TimeSpan.FromSeconds(4);
        Assert.Equal(0.5, meter.Next());
    }
}
