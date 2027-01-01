using System.Collections.Concurrent;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>A test of a <see cref="FakeHost"/>: the mutants it reaches, how often, and how it ends.</summary>
internal sealed record FakeTest(string Id, Dictionary<int, int>? Reaches = null, Func<FakeHost, TestOutcome?>? Runs = null)
{
    public DiscoveredTest Discovered { get; init; } = new(Id, Id);

    public TimeSpan Duration { get; init; } = TimeSpan.FromMilliseconds(1);

    public string? Message { get; init; }

    /// <summary>A test that fails when <paramref name="mutant"/> is active.</summary>
    public static FakeTest Kills(string id, int mutant, int hits = 1) =>
        new(id, new() { [mutant] = hits }, host => host.ActiveMutant == mutant ? TestOutcome.Failed : TestOutcome.Passed);
}

/// <summary>A host in this process: it runs <see cref="FakeTest"/>s and writes their hits to its control page.</summary>
internal sealed class FakeHost : TestHost
{
    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly IReadOnlyList<FakeTest> _tests;

    public FakeHost(ControlPage page, string application, int processId, IReadOnlyList<FakeTest> tests)
        : base(page, application)
    {
        _file = MemoryMappedFile.CreateFromFile(
            new FileStream(page.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete), null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
        _view = _file.CreateViewAccessor();
        ProcessId = processId;
        _tests = tests;
        MutantAtStart = ActiveMutant;
    }

    public override int ProcessId { get; }

    /// <summary>The memory it says it has, in bytes; it is also the most it had.</summary>
    public long Bytes { get; set; }

    /// <summary>True when it ends because its stack was full.</summary>
    public bool FullStack { get; set; }

    internal override long Memory => Bytes;

    internal override long PeakMemory => Bytes;

    internal override Task<bool> StackOverflowedAsync() => EndsLater ? CallersContext.Unfinished(Task.FromResult(FullStack)).Unwrap() : Task.FromResult(FullStack);

    /// <summary>When set, everything this host does ends a moment later.</summary>
    public bool EndsLater { get; set; }

    /// <summary>When set, this host takes a moment to end; what it does before that ends at once.</summary>
    public bool DisposesLater { get; set; }

    /// <summary>What this host waits for before it has ended.</summary>
    public Task DisposesAfter { get; set; } = Task.CompletedTask;

    public bool Killed { get; private set; }

    public bool Disposed { get; private set; }

    public int MutantAtStart { get; }

    public int ActiveMutant => _view.ReadInt32(4);

    public int HitLimit => _view.ReadInt32(16);

    /// <summary>Whether threads pause at the active mutant, and then run the original code.</summary>
    public Pauses Pauses => (Pauses)(_view.ReadInt32(28) & 6);

    public bool Captures => _view.ReadInt32(8) != 0;

    public int Discoveries { get; private set; }

    public int Disposals { get; private set; }

    /// <summary>True when a run goes on although it was given up.</summary>
    public bool IgnoresCancellation { get; set; }

    /// <summary>What this host carries over from one test to the next.</summary>
    public HashSet<string> State { get; } = [];

    /// <summary>The runs so far: the active mutant, the tests, and whether they stop at the first failure.</summary>
    public List<(int Mutant, string Tests, bool Stops)> Runs { get; } = [];

    /// <summary>Called before each run; may throw, or wait for ever.</summary>
    public Func<FakeHost, Task> BeforeRun { get; set; } = _ => Task.CompletedTask;

    public Func<FakeHost, Task> AfterEachTest { get; set; } = _ => Task.CompletedTask;

    public Func<FakeHost, Task> BeforeDiscovery { get; set; } = _ => Task.CompletedTask;

    /// <summary>False when the host cannot be used again after a stopped run.</summary>
    public bool Stoppable { get; set; } = true;

    public int StopRequests { get; private set; }

    /// <summary>What a stopped run waits for before it ends.</summary>
    public Func<FakeHost, Task> StopsAfter { get; set; } = _ => Task.CompletedTask;

    public int? MutantWhenStopped { get; private set; }

    public override Task<IReadOnlyList<DiscoveredTest>> DiscoverAsync(CancellationToken cancellationToken)
    {
        Task<IReadOnlyList<DiscoveredTest>> discovery = FindTestsAsync();
        return EndsLater ? CallersContext.Unfinished(discovery).Unwrap() : discovery;
    }

    private async Task<IReadOnlyList<DiscoveredTest>> FindTestsAsync()
    {
        Discoveries++;
        await BeforeDiscovery(this).ConfigureAwait(false);
        return [.. _tests.Select(t => t.Discovered)];
    }

    private protected override Task SendRunAsync(HostRun run, IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, CancellationToken cancellationToken)
    {
        Task running = RunTestsAsync(run, testIds, stopAtFirstFailure, cancellationToken);
        return EndsLater ? CallersContext.Unfinished(running).Unwrap() : running;
    }

    private async Task RunTestsAsync(HostRun run, IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, CancellationToken cancellationToken)
    {
        Runs.Add((ActiveMutant, string.Join(',', testIds), stopAtFirstFailure));
        await BeforeRun(this).WaitAsync(IgnoresCancellation ? CancellationToken.None : cancellationToken).ConfigureAwait(false);
        foreach (string id in testIds)
        {
            FakeTest test = _tests.Single(t => t.Id == id);
            foreach ((int mutant, int hits) in test.Reaches ?? [])
            {
                Hit(mutant, hits);
            }

            if ((test.Runs is null ? TestOutcome.Passed : test.Runs(this)) is { } outcome)
            {
                run.Add(new TestResult(id, outcome, test.Duration, test.Message));
            }

            await AfterEachTest(this).ConfigureAwait(false);
        }
    }

    private protected override Task StopRunAsync(Task run, CancellationToken cancellationToken)
    {
        Task stopping = StopAsync();
        return EndsLater ? CallersContext.Unfinished(stopping).Unwrap() : stopping;
    }

    private async Task StopAsync()
    {
        StopRequests++;
        MutantWhenStopped = ActiveMutant;
        await StopsAfter(this).ConfigureAwait(false);
        IsReusable = Stoppable;
    }

    /// <summary>Code of <paramref name="mutant"/> runs, as the runtime in a mutated assembly records it.</summary>
    public void Hit(int mutant, int times)
    {
        if (_view.ReadInt32(8) == 1)
        {
            long offset = 32 + (4L * mutant);
            _view.Write(offset, _view.ReadInt32(offset) + times);
        }
    }

    /// <summary>The active mutant went past its hit limit.</summary>
    public void ReachHitLimit(HitLimitCause cause = HitLimitCause.Hits) => _view.Write(24, (int)cause);

    public override Task KillAsync()
    {
        Killed = true;
        return DisposeAsync().AsTask();
    }

    public override ValueTask DisposeAsync()
    {
        Disposed = true;
        Disposals++;
        _view.Dispose();
        _file.Dispose();
        Page.Dispose();
        return EndsLater || DisposesLater ? new ValueTask(CallersContext.Unfinished(true)) : new ValueTask(DisposesAfter);
    }
}

/// <summary>Starts <see cref="FakeHost"/>s that all have the same tests.</summary>
internal sealed class FakePlatforms(params FakeTest[] tests) : ITestPlatforms
{
    private readonly Lock _lock = new();

    public List<FakeHost> Hosts { get; } = [];

    /// <summary>What was asked for: the platform and the application.</summary>
    public List<string> Starts { get; } = [];

    /// <summary>When set, the starts and what the hosts do end a moment later.</summary>
    public bool EndsLater { get; set; }

    public bool IsVsTest { get; set; }

    public bool HasVsTest { get; set; }

    /// <summary>True when a start on Microsoft.Testing.Platform fails, by the number of the start (from 1).</summary>
    public Func<int, bool> MtpFails { get; set; } = _ => false;

    /// <summary>Called for each host before it is handed out.</summary>
    public Action<FakeHost> Configure { get; set; } = _ => { };

    /// <summary>What a start on Microsoft.Testing.Platform waits for.</summary>
    public Task StartsAfter { get; set; } = Task.CompletedTask;

    public Func<int, TimeSpan?> Cpu { get; set; } = _ => TimeSpan.Zero;

    /// <summary>The .runsettings file each host was started with.</summary>
    public ConcurrentBag<RunSettings?> Settings { get; } = [];

    public ConcurrentDictionary<string, JsonElement>? VsTestCases { get; private set; }

    public bool IsVsTestProject(string testApplication)
    {
        Assert.True(File.Exists(testApplication));
        return IsVsTest;
    }

    public bool HasVsTestHost(string testApplication) => HasVsTest;

    public TimeSpan? CpuTime(int processId) => Cpu(processId);

    public Task<TestHost> StartMtpAsync(string testApplication, ControlPage page, RunSettings? settings, CancellationToken cancellationToken)
    {
        Settings.Add(settings);
        Task<TestHost> start = StartAfterAsync(testApplication, page);
        return EndsLater ? CallersContext.Unfinished(start).Unwrap() : start;
    }

    private async Task<TestHost> StartAfterAsync(string testApplication, ControlPage page)
    {
        await StartsAfter.ConfigureAwait(false);
        return await Start("mtp", testApplication, page, MtpFails).ConfigureAwait(false);
    }

    public Task<TestHost> StartVsTestAsync(string testApplication, ControlPage page, ConcurrentDictionary<string, JsonElement> testCases, RunSettings? settings, CancellationToken cancellationToken)
    {
        Settings.Add(settings);
        testCases.ShouldBeSameAs(VsTestCases ??= testCases);
        Task<TestHost> start = Start("vstest", testApplication, page, _ => false);
        return EndsLater ? CallersContext.Unfinished(start).Unwrap() : start;
    }

    private Task<TestHost> Start(string platform, string testApplication, ControlPage page, Func<int, bool> fails)
    {
        lock (_lock)
        {
            Starts.Add($"{platform} {Path.GetFileName(testApplication)}");
            if (fails(Starts.Count))
            {
                page.Dispose();
                return Task.FromException<TestHost>(new HostFailedException("no start"));
            }

            var host = new FakeHost(page, testApplication, processId: 100 + Hosts.Count + 1, tests) { EndsLater = EndsLater };
            Configure(host);
            Hosts.Add(host);
            return Task.FromResult<TestHost>(host);
        }
    }
}

/// <summary>A clock that goes on by the same step each time it is read.</summary>
internal sealed class SteppingTime(TimeSpan step) : TimeProvider
{
    private long _now = TimeSpan.TicksPerDay;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Add(ref _now, step.Ticks);
}

/// <summary>A test project's output as the runners see it: the test application and the project under test, and the mutated copy of that.</summary>
internal sealed class FakeOutput : IDisposable
{
    public FakeOutput()
    {
        Directory.CreateDirectory(Output);
        Directory.CreateDirectory(Path.Combine(Root, "mutated"));
        File.WriteAllText(Application, "tests");
        File.WriteAllText(Path.Combine(Output, "Shop.dll"), "original");
        File.WriteAllText(Mutated, "mutated");
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("mutate-output-").FullName;

    public string Output => Path.Combine(Root, "bin");

    public string Application => Path.Combine(Output, "Shop.Tests.dll");

    public string Mutated => Path.Combine(Root, "mutated", "Shop.dll");

    public string Work => Path.Combine(Root, "work");

    public void Dispose() => TestSandbox.TryDeleteDirectory(Root);
}
