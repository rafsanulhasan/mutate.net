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
        long start = Environment.TickCount64;
        TimeSpan? before = MachineLoad.BusyTime();
        while (Environment.TickCount64 - start < 200)
        {
            Thread.SpinWait(1000);
        }

        TimeSpan? after = MachineLoad.BusyTime();
        TimeSpan passed = TimeSpan.FromMilliseconds(Environment.TickCount64 - start);

        Assert.NotNull(before);
        Assert.NotNull(after);
        // The counters are as coarse as 1/64 s per core.
        Assert.InRange(after.Value - before.Value, TimeSpan.FromMilliseconds(50), (passed + TimeSpan.FromMilliseconds(100)) * Cores);
        // The machine has not been busy for longer than its cores exist.
        Assert.InRange(before.Value, TimeSpan.FromMilliseconds(1), TimeSpan.FromDays(3650) * Cores);
    }

    /// <summary>The machine's, which this process may have to share: on Windows <c>start /affinity</c> gives it only some.</summary>
    private static int Cores => Math.Max(Environment.ProcessorCount, int.TryParse(Environment.GetEnvironmentVariable("NUMBER_OF_PROCESSORS"), out int all) ? all : 0);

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
    public void A_first_collection_that_goes_on_in_the_background_is_waited_for()
    {
        // The first collection of a process has no figures until it ends.
        var collected = new List<int>();
        MemoryUse memory = default;

        Should.NotThrow(() => memory = MachineLoad.Memory(collected.Add, () => collected.Contains(2) ? (1, new MemoryUse(300, 1000)) : (0, new MemoryUse(0, 1000))));

        Assert.Multiple(
            () => memory.ShouldBe(new MemoryUse(300, 1000)),
            () => collected.ShouldBe([0, 2]));
    }

    [Fact]
    public void Figures_that_are_there_need_no_full_collection()
    {
        var collected = new List<int>();

        MachineLoad.Memory(collected.Add, () => (7, new MemoryUse(300, 1000))).ShouldBe(new MemoryUse(300, 1000));

        collected.ShouldBe([0]);
    }

    /// <summary>A folder with the files of a Linux system, as far as a test writes them.</summary>
    private sealed class FakeLinux : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("mutate-proc-").FullName;

        public string Write(string path, string text)
        {
            string file = Path.Combine([Root, .. path.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return file;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    [Theory]
    [InlineData("0::/run\n", "run/memory.stat", "anon 5\nactive_file 900\nfile_mapped 200\n", 700)] // version 2
    [InlineData("0::/outside/of/the/container\n", "memory.stat", "active_file 900\nfile_mapped 200\n", 700)]
    [InlineData("4:cpu:/x\n5:memory:/run\n", "memory/run/memory.stat", "active_file 1\ntotal_active_file 900\ntotal_mapped_file 100\n", 800)] // version 1
    [InlineData("5:memory:/run\n", "memory/run/memory.stat", "total_active_file 900\n", 900)]
    [InlineData("5:memory:/run\n", "memory/run/memory.stat", "total_active_file 100\ntotal_mapped_file 900\n", 0)]
    [InlineData("5:memory:/run\n", "memory/run/memory.stat", "total_rss 100\n", 0)]
    [InlineData("5:cpu:/run\n", "memory.stat", "active_file 900\n", 0)]
    public void Files_that_the_system_can_drop_are_not_in_use_in_a_container(string group, string file, string stat, long expected)
    {
        using var linux = new FakeLinux();
        linux.Write("proc/meminfo", "MemTotal:       16000 kB\nMemFree: 1 kB\n");
        linux.Write("proc/self/cgroup", group);
        linux.Write("cgroup/" + file, stat);
        string proc = Path.Combine(linux.Root, "proc");
        string cgroup = Path.Combine(linux.Root, "cgroup");

        Assert.Multiple(
            () => MachineLoad.FileCache(1000 * 1024, proc, cgroup).ShouldBe(expected),
            // All of the machine's memory: the runtime does not count such files then.
            () => MachineLoad.FileCache(16000 * 1024, proc, cgroup).ShouldBe(0));
    }

    [Fact]
    public void A_system_without_such_files_drops_none()
    {
        using var linux = new FakeLinux();
        long dropped = -1;

        Should.NotThrow(() => dropped = MachineLoad.FileCache(1000, linux.Root, linux.Root));

        dropped.ShouldBe(0);
    }

    [Fact]
    public void A_process_is_as_large_as_what_only_it_has()
    {
        using var linux = new FakeLinux();
        linux.Write("42/status", "Name:\tShop.Tests\nVmRSS:\t  900 kB\nRssAnon:\t  300 kB\n");

        Assert.Multiple(
            () => MachineLoad.MemoryOf(42, linux.Root).ShouldBe(300 * 1024),
            // Other systems: the working set.
            () => MachineLoad.MemoryOf(Environment.ProcessId, linux.Root).ShouldBeGreaterThan(1024 * 1024),
            () => MachineLoad.MemoryOf(Environment.ProcessId).ShouldBeGreaterThan(1024 * 1024),
            () => MachineLoad.MemoryOf(int.MaxValue).ShouldBe(0),
            () => MachineLoad.PeakMemoryOf(Environment.ProcessId).ShouldBeGreaterThan(1024 * 1024),
            () => MachineLoad.PeakMemoryOf(int.MaxValue).ShouldBe(0));
    }

    [Fact]
    public void The_peak_of_a_process_is_the_most_it_had()
    {
        using var linux = new FakeLinux();
        linux.Write("42/status", "Name:\tdotnet\nVmHWM:\t  900 kB\nRssAnon:\t  300 kB\n");

        MachineLoad.MemoryOf(42, linux.Root, peak: true).ShouldBe(900 * 1024);
    }

    [Theory]
    [InlineData(200, 64_000, 2048)] // never less than 2 GB
    [InlineData(700, 64_000, 2800)] // four times what the tests need
    [InlineData(200, 4_000, 1000)] // a quarter of a small machine
    [InlineData(700, 4_000, 2800)]
    [InlineData(0, 0, 2048)] // a system that does not tell
    public void A_test_process_may_take_four_times_what_the_tests_need(long peak, long total, long expected) =>
        HostMemory.LimitFor(peak * Megabyte, total * Megabyte).ShouldBe(expected * Megabyte);

    private const long Megabyte = 1024 * 1024;

    [Fact(SkipUnless = nameof(OnWindows), Skip = "Windows only")]
    public void Windows_tells_the_working_set_of_one_process_as_dotnet_does()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        long ours = Should.NotThrow(() => MachineLoad.MemoryOf(Environment.ProcessId));

        // It changes between the two looks, but not to half or double.
        Assert.Multiple(
            () => ours.ShouldBeGreaterThan(self.WorkingSet64 / 2),
            () => ours.ShouldBeLessThan(self.WorkingSet64 * 2),
            // Process 0 is the idle one, which nobody may open.
            () => MachineLoad.MemoryOf(0).ShouldBe(0));
    }

    [Theory]
    [InlineData("nr_free_pages 5\noom_kill 12\n", 12L)]
    [InlineData("nr_free_pages 5\n", null)]
    [InlineData("oom_kill many\n", null)]
    [InlineData(null, null)]
    public void Linux_counts_the_processes_it_ended(string? vmstat, long? expected)
    {
        using var linux = new FakeLinux();
        string file = vmstat is null ? Path.Combine(linux.Root, "none") : linux.Write("vmstat", vmstat);

        MachineLoad.OutOfMemoryKills(file).ShouldBe(expected);
        (MachineLoad.OutOfMemoryKills() is null or >= 0).ShouldBeTrue();
    }

    [Fact]
    public void A_test_process_goes_before_others_when_memory_runs_out()
    {
        using var linux = new FakeLinux();
        string file = linux.Write("42/oom_score_adj", "0\n");

        Should.NotThrow(() => MachineLoad.EndFirst(file));
        // One that has ended by now, and a file that is a folder.
        Should.NotThrow(() => MachineLoad.EndFirst(Path.Combine(linux.Root, "43", "oom_score_adj")));
        Should.NotThrow(() => MachineLoad.EndFirst(int.MaxValue));

        Assert.Multiple(
            () => File.ReadAllText(file).ShouldBe("800"),
            () => Directory.Exists(Path.Combine(linux.Root, "43")).ShouldBeFalse());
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
