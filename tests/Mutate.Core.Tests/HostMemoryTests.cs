namespace MutateNet.Core.Tests;

/// <summary>Who gets the memory of a machine with little of it, with made-up figures.</summary>
public sealed class HostMemoryTests
{
    private const long Megabyte = 1024 * 1024;

    private sealed class Machine : TimeProvider
    {
        private readonly HashSet<int> _running = [];

        public Machine(long totalMegabytes, long usedMegabytes)
        {
            Used = usedMegabytes;
            Memory = new HostMemory(
                () => new MemoryUse((Used + _running.Sum(SizeOf)) * Megabyte, totalMegabytes * Megabyte),
                pid => SizeOf(pid) * Megabyte,
                () => Kills,
                EndsFirst.Add,
                this);
        }

        public HostMemory Memory { get; }

        /// <summary>Used by everything but the test processes.</summary>
        public long Used { get; set; }

        /// <summary>What each test process takes.</summary>
        public long Size { get; set; } = 100;

        public Dictionary<int, long> Sizes { get; } = [];

        public long? Kills { get; set; } = 7;

        public List<int> EndsFirst { get; } = [];

        public TimeSpan Now { get; set; } = TimeSpan.FromHours(1);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;

        // Waiting for room takes no time here, but the others go on meanwhile.
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Now += dueTime;
            WhileWaiting();
            return System.CreateTimer(callback, state, TimeSpan.Zero, period);
        }

        public Action WhileWaiting { get; set; } = () => { };

        public void Run(HostMemory.Pool pool, int pid)
        {
            _running.Add(pid);
            pool.Started(pid);
        }

        public void End(HostMemory.Pool pool, int pid)
        {
            _running.Remove(pid);
            pool.Ended(pid);
        }

        private long SizeOf(int pid) => Sizes.GetValueOrDefault(pid, Size);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Func<Task<bool>> Nothing => () => Task.FromResult(false);

    /// <summary>Starts processes until memory allows no more, and returns how many there are.</summary>
    private static async Task<int> FillAsync(Machine machine, HostMemory.Pool pool, int firstPid = 1)
    {
        int count = 0;
        while (count < 100 && await pool.MayStartAsync(first: count == 0, Token))
        {
            machine.Run(pool, firstPid + count++);
        }

        return count;
    }

    [Theory]
    [InlineData(1000, 300, 6)] // 600 MB beside what stays free: 6 of 100 MB
    [InlineData(2000, 300, 15)]
    [InlineData(1000, 990, 1)] // one there has to be
    [InlineData(0, 0, 100)] // a system that tells nothing
    public async Task As_many_processes_start_as_fit(long total, long used, int processes)
    {
        var machine = new Machine(total, used);
        int? told = null;
        machine.Memory.Limited = n => told = told is null ? n : throw new InvalidOperationException("Told twice.");
        HostMemory.Pool pool = machine.Memory.Join(Nothing);
        int started = 0;

        await Should.NotThrowAsync(async () => started = await FillAsync(machine, pool));
        bool more = await pool.MayStartAsync(first: false, Token);

        if (more)
        {
            pool.Failed();
        }

        Assert.Multiple(
            () => started.ShouldBe(processes),
            () => more.ShouldBe(total == 0),
            () => told.ShouldBe(total == 0 ? null : processes),
            () => machine.Memory.Running.ShouldBe(processes),
            () => machine.EndsFirst.ShouldBe(Enumerable.Range(1, processes)));
    }

    [Fact]
    public async Task Processes_that_have_only_just_started_count_as_large_as_the_others_get()
    {
        var machine = new Machine(1000, 300) { Size = 10 };
        HostMemory.Pool pool = machine.Memory.Join(Nothing);

        // 150 MB each until one has run.
        (await FillAsync(machine, pool)).ShouldBe(4);

        machine.Sizes[1] = 200;
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();

        // Two of them are gone; what the large one took stays the measure.
        machine.End(pool, 1);
        machine.End(pool, 2);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
        // One that is about to start counts too.
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();
        pool.Failed();
        (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
        // A process that starts in any case is counted the same way.
        pool.Failed();
        pool.Starting();
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_process_that_fills_the_memory_is_no_measure_for_the_others()
    {
        var machine = new Machine(1000, 100);
        HostMemory.Pool pool = machine.Memory.Join(Nothing);
        for (int pid = 1; pid <= 4; pid++)
        {
            (await pool.MayStartAsync(first: pid == 1, Token)).ShouldBeTrue();
            machine.Run(pool, pid);
        }

        // A mutant in the fourth one takes all there is, and then that process is gone.
        machine.Sizes[4] = 550;
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();
        machine.End(pool, 4);

        (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
        pool.Failed();

        // Many processes later the first ones are forgotten.
        machine.Size = 200;
        for (int pid = 100; pid < 140; pid++)
        {
            (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
            machine.Run(pool, pid);
            (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();
            machine.End(pool, pid);
        }

        pool.NotEnough().Message.ShouldContain("a test process takes about 200 MB");
    }

    [Fact]
    public async Task One_more_process_may_run_again_after_a_minute_without_a_loss()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool pool = machine.Memory.Join(Nothing);
        await FillAsync(machine, pool);
        machine.Kills = 9;
        pool.LostOne().ShouldBeTrue();
        pool.LostOne().ShouldBeTrue();
        machine.End(pool, 1);
        machine.End(pool, 2);

        machine.Now += TimeSpan.FromSeconds(59);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();
        machine.Now += TimeSpan.FromSeconds(1);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
        machine.Run(pool, 7);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse("one more each minute");
        machine.Now += TimeSpan.FromMinutes(1);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_pool_without_a_process_gets_the_place_of_an_idle_one()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool unit = null!;
        int ended = 0;
        unit = machine.Memory.Join(() =>
        {
            machine.End(unit, ++ended);
            return Task.FromResult(true);
        });
        HostMemory.Pool integration = machine.Memory.Join(Nothing);
        await FillAsync(machine, unit);

        (await integration.MayStartAsync(first: true, Token)).ShouldBeTrue();
        machine.Run(integration, 50);

        Assert.Multiple(
            () => ended.ShouldBe(1),
            () => machine.Memory.Running.ShouldBe(6));
    }

    [Fact]
    public async Task A_pool_without_a_process_waits_until_one_of_the_others_is_idle()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool unit = null!;
        int looks = 0;
        unit = machine.Memory.Join(() =>
        {
            if (++looks < 3)
            {
                return Task.FromResult(false);
            }

            machine.End(unit, 1);
            return Task.FromResult(true);
        });
        HostMemory.Pool integration = machine.Memory.Join(Nothing);
        await FillAsync(machine, unit);

        await Should.NotThrowAsync(() => integration.MayStartAsync(first: true, Token));

        looks.ShouldBe(3);
    }

    [Fact]
    public async Task Waiting_for_room_ends_when_the_run_is_stopped()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool unit = machine.Memory.Join(Nothing);
        HostMemory.Pool integration = machine.Memory.Join(Nothing);
        await FillAsync(machine, unit);
        using var stop = new CancellationTokenSource();
        machine.WhileWaiting = stop.Cancel;

        await Should.ThrowAsync<OperationCanceledException>(() => integration.MayStartAsync(first: true, stop.Token));

        machine.Memory.Running.ShouldBe(6);
    }

    [Fact]
    public async Task A_busy_pool_gets_an_idle_process_of_another_one_at_a_time()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool unit = null!;
        int ended = 0;
        unit = machine.Memory.Join(() =>
        {
            machine.End(unit, ++ended);
            return Task.FromResult(true);
        });
        HostMemory.Pool integration = machine.Memory.Join(Nothing);
        await FillAsync(machine, unit);
        await integration.MayStartAsync(first: true, Token);
        machine.Run(integration, 50);

        // Unit has 5 idle ones.
        (await integration.MayStartAsync(first: false, Token)).ShouldBeTrue();
        machine.Run(integration, 51);
        (await integration.MayStartAsync(first: false, Token)).ShouldBeFalse("each move costs a start, so they are a while apart");
        for (int pid = 52; pid <= 54; pid++)
        {
            machine.Now += TimeSpan.FromSeconds(1);
            (await integration.MayStartAsync(first: false, Token)).ShouldBeTrue();
            machine.Run(integration, pid);
        }

        machine.Now += TimeSpan.FromSeconds(1);
        (await integration.MayStartAsync(first: false, Token)).ShouldBeFalse("the last one of a pool stays");
        ended.ShouldBe(5);
    }

    [Fact]
    public async Task An_idle_process_ends_when_memory_is_short_and_there_is_another()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool pool = machine.Memory.Join(Nothing);
        await FillAsync(machine, pool);
        pool.ShouldEndIdle().ShouldBeFalse();

        machine.Used = 350;
        pool.ShouldEndIdle().ShouldBeFalse("it looks only a few times a second");
        machine.Now += TimeSpan.FromMilliseconds(250);
        pool.ShouldEndIdle().ShouldBeTrue();

        for (int pid = 1; pid <= 5; pid++)
        {
            machine.End(pool, pid);
        }

        machine.Used = 950;
        machine.Now += TimeSpan.FromMilliseconds(250);
        pool.ShouldEndIdle().ShouldBeFalse("the last one stays");
    }

    [Fact]
    public async Task After_the_system_ended_a_process_fewer_run_at_once()
    {
        var machine = new Machine(1000, 300);
        HostMemory.Pool pool = machine.Memory.Join(Nothing);
        await FillAsync(machine, pool);
        pool.LostOne().ShouldBeFalse();

        machine.Kills = 8;

        pool.LostOne().ShouldBeTrue();
        pool.LostOne().ShouldBeFalse("each is asked about once");
        machine.End(pool, 1);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeFalse();
        machine.End(pool, 2);
        (await pool.MayStartAsync(first: false, Token)).ShouldBeTrue();
        pool.NotEnough().Message.ShouldBe(
            "Not enough memory: the system ended test processes again and again, also with only 5 at a time. There are 1000 MB, and a test process takes about 100 MB beside mutate.net itself. Give the machine or the container more memory, or test less at once with --concurrency 1.");
    }

    [Fact]
    public void A_system_that_does_not_count_its_kills_never_lost_one()
    {
        var machine = new Machine(1000, 300) { Kills = null };

        machine.Memory.Join(Nothing).LostOne().ShouldBeFalse();

        Should.Throw<ArgumentNullException>(() => machine.Memory.Join(null!));
    }

    [Theory]
    [InlineData(1000, 300, 200, 3)]
    [InlineData(10_000, 300, 1000, 9)] // no more than 512 MB stay free
    [InlineData(1000, 1000, 200, 1)]
    [InlineData(0, 0, 200, int.MaxValue)]
    public void Processes_of_a_known_size_are_as_many_as_fit(long total, long used, long each, int expected) =>
        HostMemory.ProcessesThatFit(new MemoryUse(used * Megabyte, total * Megabyte), each * Megabyte).ShouldBe(expected);

    [Fact]
    public void The_figures_of_this_machine_work()
    {
        Assert.Multiple(
            () => HostMemory.ProcessesThatFit(Megabyte).ShouldBeGreaterThan(0),
            () => new HostMemory().Running.ShouldBe(0),
            () => HostMemory.Warning().ShouldBe(HostMemory.Warning(MachineLoad.Memory())));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(3999, true)]
    [InlineData(4000, false)]
    public void Little_memory_is_less_than_what_a_build_and_the_tests_need_together(long total, bool little) => Assert.Multiple(
        () => HostMemory.IsLittle(new MemoryUse(0, total * Megabyte)).ShouldBe(little),
        () => HostMemory.IsLittle().ShouldBe(HostMemory.IsLittle(MachineLoad.Memory())));

    [Theory]
    [InlineData(0, null)]
    [InlineData(899, "note: only 899 MB of memory here. mutate.net needs about 1 GB for a small project, and more for a large one; the system may end it without a message.")]
    [InlineData(900, null)]
    public void Very_little_memory_is_told_at_the_start(long total, string? expected) =>
        HostMemory.Warning(new MemoryUse(0, total * Megabyte)).ShouldBe(expected);
}
