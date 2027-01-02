using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using MutateNet.Core;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Mtp;

/// <summary>Settings for <see cref="MtpTestRunner"/>.</summary>
public sealed class MtpTestRunnerOptions
{
    /// <summary>The built test application (the test project's output .dll), outside the sandbox.</summary>
    public required string TestApplicationPath { get; init; }

    /// <summary>The mutated assembly to put in place of the original in the sandbox.</summary>
    public string? MutatedAssemblyPath { get; init; }

    /// <summary>
    /// More mutated assemblies, for a solution run: each one the test output holds replaces its original. Their
    /// mutant ids must not overlap (and <see cref="MutantCount"/> is the highest over all of them).
    /// </summary>
    public IReadOnlyList<string> MutatedAssemblyPaths { get; init; } = [];

    /// <summary>The number of mutants in the mutated assemblies (the highest id).</summary>
    public required int MutantCount { get; init; }

    /// <summary>A directory the runner may delete and fill: the sandbox copy and the control pages go here.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>How many warm hosts run mutants at once.</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>
    /// The most hosts the pool may grow to when the scheduler runs more mutants at once than <see cref="Concurrency"/>
    /// (automatic concurrency, see <see cref="SchedulerOptions.MaxConcurrency"/>); null or less: <see cref="Concurrency"/>.
    /// Hosts only start when a run finds none idle, so the pool never holds more than the runs going at once.
    /// </summary>
    public int? MaxConcurrency { get; init; }

    /// <summary>What the tests can reach, for their fingerprints in the result cache; null leaves tests without one.</summary>
    public Task<ITestDependencies?>? Dependencies { get; init; }

    /// <summary>The source file of each mutant, as a full path, for <see cref="Dependencies"/>.</summary>
    public IReadOnlyDictionary<int, string> MutantFiles { get; init; } = new Dictionary<int, string>();

    /// <summary>The least limit for a run without a mutant of tests whose time is known. Slow ones get more.</summary>
    public TimeSpan CoverageTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The limit for each test when it runs for the first time, and nobody knows yet how long it takes.</summary>
    public TimeSpan FirstRunTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Leaves <see cref="WorkingDirectory"/> in place on dispose instead of deleting it, to look into a run.</summary>
    public bool KeepWorkingDirectory { get; init; }

    /// <summary>Selects the tests to run, in the coverage pass and so for every mutant; null runs every test.</summary>
    public TestFilter? TestFilter { get; init; }

    /// <summary>
    /// The test project's .runsettings file; null for none. Its filter is not applied by itself: put it in
    /// <see cref="TestFilter"/> (<see cref="RunSettings.Combine"/>).
    /// </summary>
    public RunSettings? RunSettings { get; init; }

    /// <summary>
    /// Tests to leave out as if they were not there: architecture tests, which read the assembly from disk and would judge
    /// the mutated one, with its added types (see <see cref="ArchitectureTestRunner"/>). Null leaves none out.
    /// </summary>
    public Func<DiscoveredTest, bool>? LeaveOut { get; init; }

    /// <summary>
    /// How many tests share one run request in the coverage pass; null picks it from the number of tests in the
    /// suite, selected or not (one per request up to <see cref="MtpTestRunner.ExactCoverageLimit"/> tests, or
    /// <see cref="MtpTestRunner.ExactCoverageLimitWhenCheap"/>). Some frameworks find every test
    /// again for each request, so a request costs time in proportion to the size of the suite: one per test makes the
    /// pass grow with the square of it. The tests of a batch share its coverage.
    /// </summary>
    public int? CoverageBatchSize { get; init; }

    /// <summary>Called as the coverage pass goes, after each batch of tests.</summary>
    public Action<CoverageProgress>? CoverageProgress { get; init; }

    /// <summary>
    /// The seed FsCheck and CsCheck tests generate their inputs from, the same in every run (see
    /// <see cref="PropertyTestInputs"/>); null leaves them random.
    /// </summary>
    public long? PropertySeed { get; init; } = PropertyTestInputs.DefaultSeed;

    /// <summary>Called once, before the first host starts, when the test project uses FsCheck or CsCheck and <see cref="PropertySeed"/> is set.</summary>
    public Action<PropertyTestInputsResult>? PropertyInputsFixed { get; init; }

    /// <summary>
    /// How long Playwright waits by default for an element or a page (see <see cref="PlaywrightTimeouts"/>); null leaves
    /// its own 30 seconds.
    /// </summary>
    public TimeSpan? PlaywrightTimeout { get; init; } = PlaywrightTimeouts.DefaultTimeout;

    /// <summary>Called once, before the first host starts, when the test project uses Playwright and <see cref="PlaywrightTimeout"/> is set.</summary>
    public Action<PlaywrightTimeoutsResult>? PlaywrightTimeoutSet { get; init; }

    /// <summary>
    /// True when tests run code as often as time or thread scheduling decides (CsCheck's <c>Faster</c> and
    /// <c>SampleParallel</c>, a page that renders while a browser waits), so that a lower count the second time is no sign of state left in the process.
    /// </summary>
    public bool HitCountsVary { get; init; }

    /// <summary>Compiles the sandbox's assemblies ahead of time, so that test processes start faster; null leaves them as they are.</summary>
    public Precompiler? Precompiler { get; init; }

    /// <summary>Adds guards for endless loops and recursion to the mutated assemblies; null leaves them as they are.</summary>
    public LoopGuards? Guards { get; init; }

    /// <summary>The memory that the hosts of every runner of the run share; null when this is the only one.</summary>
    public HostMemory? Memory { get; init; }

    /// <summary>Records the sandbox copy, host start-ups and stops, discovery and coverage requests; null records nothing.</summary>
    public RunTimings? Timings { get; init; }
}

/// <summary>
/// Runs a Microsoft.Testing.Platform or VSTest test project against a mutated assembly. The test output is copied to a
/// sandbox once (its assemblies hard-linked where possible), with the mutated assembly in place of the original;
/// every host runs from that copy with its own control page. Hosts stay warm across mutants and are replaced only
/// after a timeout or a crash. Disposing the runner stops the hosts and deletes the working directory.
/// </summary>
public sealed class MtpTestRunner : ITestRunner
{
    private static readonly Comparer<(string? Name, string Id)> s_byName = Comparer<(string? Name, string Id)>.Create(static (a, b) =>
        string.CompareOrdinal(a.Name, b.Name) is int byName and not 0 ? byName : string.CompareOrdinal(a.Id, b.Id));

    private readonly MtpTestRunnerOptions _options;
    private readonly ITestPlatforms _platforms;
    private readonly TimeProvider _time;
    private readonly HostMemory.Pool _memory;
    // Null: a host ended without a successor, and whoever waits for one may start it.
    private readonly Channel<TestHost?> _idle = Channel.CreateUnbounded<TestHost?>();
    private readonly List<TestHost> _all = [];
    private readonly Lock _lock = new();
    private string? _sandboxApplication;
    // Part of every fingerprint, so a verdict reached with other inputs or waits is not reused.
    private string _inputs = "";
    private volatile bool _vsTest;
    private volatile bool _mtpStarted;
    // VSTest runs a test by its whole test case, not its id: what the first host discovered, for every host.
    private readonly ConcurrentDictionary<string, JsonElement> _vsTestCases = new(StringComparer.Ordinal);
    // xUnit v3 only: the classes of the tests, for every host.
    private XunitClassSelection? _classes;
    private NUnitSelection? _nunit;
    // From the coverage pass: how long each test takes, and how often each mutant's code may run.
    private Dictionary<string, TimeSpan> _baselines = [];
    private int[]? _loopLimits;
    // How often each guard counted in the coverage pass, from the first one on; and the highest counter of a page.
    private long[] _guardCounts = [];
    private int _slots;
    // From the coverage pass: the tests, and the mutants that they reached only the second time.
    private TestCoverage[] _covered = [];
    private HashSet<int> _onlyLater = [];
    private bool _optimize = true;
    private bool _optimized;
    private int _nextPage;
    private int _starting;
    private int _coverageRequests;
    // True when the mutant's host was found broken, false when it stopped before anyone could tell.
    private readonly ConcurrentDictionary<int, bool> _doubtful = new();
    // For the mutants with a process of their own: what each killing test passed after without a mutant, the tests that
    // failed there, and those that fail when a list of them runs in the project's own order.
    private readonly ConcurrentDictionary<string, PassedAfter> _passedAfter = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _needOrder = new(StringComparer.Ordinal);
    // The mutants that each test killed before the tests that come first in the project had run.
    private readonly ConcurrentDictionary<string, EarlyKills> _earlyKills = new(StringComparer.Ordinal);
    // The mutants that survived in a warm host, and whether the project keeps state in the process at all.
    private readonly ConcurrentDictionary<int, bool> _survivedWarm = new();
    private bool _keepsState;
    private int _lostInARow;
    // The most that a test host took without a mutant, and how much one may take with a mutant; 0 until it is known.
    private long _memoryPeak;
    private long _memoryLimit;
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlySet<string>>>> _failuresTogether = new(StringComparer.Ordinal);

    /// <summary>Creates a runner. Nothing starts until the first call.</summary>
    public MtpTestRunner(MtpTestRunnerOptions options)
        : this(options, new TestPlatforms(), TimeProvider.System)
    {
    }

    internal MtpTestRunner(MtpTestRunnerOptions options, ITestPlatforms platforms, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _platforms = platforms;
        _time = time;
        _memory = (options.Memory ?? new HostMemory()).Join(EndIdleAsync);
    }

    /// <summary>The tests found by the coverage pass, by id.</summary>
    public IReadOnlyDictionary<string, DiscoveredTest> Tests { get; private set; } = new Dictionary<string, DiscoveredTest>();

    /// <summary>Hosts started so far, replacements included.</summary>
    public int HostsStarted => _nextPage;

    /// <summary>True when the test project runs on VSTest, known once the first host has started.</summary>
    public bool UsesVsTest => _vsTest;

    /// <summary>The run requests the coverage pass made (one per batch of tests).</summary>
    public int CoverageRequests => _coverageRequests;

    /// <summary>Verdicts put in doubt because their host failed a killing test without a mutant, or stopped before that was checked.</summary>
    public int DoubtfulVerdicts => _doubtful.Count;

    /// <summary>
    /// How many kills a warm host makes before their killing tests run again, together, with no mutant active. One
    /// request per kill would cost as much as the kill itself. Projects whose code keeps state pay that for every kill after another mutant.
    /// </summary>
    internal const int KillsPerCheck = 25;

    /// <summary>How often a mutant, or a batch of the coverage pass, may lose its host to a lack of memory before the run gives up.</summary>
    internal const int MaxLost = 4;

    /// <summary>How many tests may end the process with a mutant before the search for one that fails is given up.</summary>
    internal const int MaxCrashes = 5;

    /// <summary>How many mutants in a row may lose all their hosts that way before the run gives up.</summary>
    internal const int MaxLostInARow = 3;

    /// <summary>Why a mutant that lost all its hosts that way has no verdict.</summary>
    internal const string OutOfMemoryReason = "The system ended every test process of this mutant because memory ran out.";

    /// <summary>How the sandbox was filled, once the first host has started.</summary>
    public SandboxStats? Sandbox { get; private set; }

    /// <summary>Up to this many tests, the automatic coverage batch size is 1: each test's coverage is its own.</summary>
    public const int ExactCoverageLimit = 256;

    /// <summary>
    /// <see cref="ExactCoverageLimit"/> where a request costs the same however many tests the project has. The more exact the coverage, the
    /// fewer tests a surviving mutant has to run.
    /// </summary>
    public const int ExactCoverageLimitWhenCheap = 5_000;

    /// <summary>
    /// How much time the search for the tests of a mutant in code that runs once per process may take, as a share of what one run of all tests
    /// takes once the process is there. About a fifth of such mutants survive and run every test, and about half
    /// of that time is saved. The start of the process is not: each of them has one of its own either way.
    /// </summary>
    private const double ShareWorthSpending = 0.1;

    /// <summary>The automatic coverage batch size is at most this.</summary>
    public const int MaxCoverageBatchSize = 100;

    /// <summary>
    /// The number of tests that share a coverage run request, so that the pass makes at most about
    /// <see cref="ExactCoverageLimit"/> requests, or <see cref="ExactCoverageLimitWhenCheap"/> (and never batches more than
    /// <see cref="MaxCoverageBatchSize"/> tests).
    /// </summary>
    public static int CoverageBatchSizeFor(int tests, bool cheap = false)
    {
        int limit = cheap ? ExactCoverageLimitWhenCheap : ExactCoverageLimit;
        return Math.Clamp((tests + limit - 1) / limit, 1, MaxCoverageBatchSize);
    }

    /// <summary>
    /// Whether a request finds only its own tests: xUnit v3 and NUnit look through the classes that hold them, and the VSTest adapters of
    /// xUnit v2 and MSTest rebuild them from what discovery found.
    /// </summary>
    private bool RequestsAreCheap => _classes is not null || _nunit is not null
        || (_vsTest && !File.Exists(Path.Combine(Path.GetDirectoryName(_sandboxApplication)!, NUnitSelection.FileName)));

    /// <inheritdoc />
    /// <remarks>
    /// One host discovers the tests (what it reaches meanwhile is static coverage); the test filter picks among them.
    /// The selected tests, sorted by name so that a batch holds the tests of the same classes, then run in batches on
    /// every host at once, each batch in one request with coverage on. A test is attributed what its batch reached;
    /// the batch's hit counts go to its first test, so the totals the hit limit is derived from stay exact. Each batch
    /// that reaches a mutant then runs once more in the same host, to find the code and the tests that depend on what
    /// an earlier run left in the process (see <see cref="CoverageResult.ProcessStateMutantIds"/>).
    /// </remarks>
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        CoverageResult coverage = await CoverAsync(cancellationToken).ConfigureAwait(false);
        if (!_optimized || coverage.Tests.All(t => t.Passed))
        {
            return coverage;
        }

        // A test can see that the code was optimized, by the methods on the stack for example. The code as it was built decides.
        await EndIdleHostsAsync().ConfigureAwait(false);
        lock (_lock)
        {
            _optimize = false;
            _sandboxApplication = null;
        }

        return await CoverAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<CoverageResult> CoverAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        IReadOnlyList<DiscoveredTest> discovered;
        int[] staticHits;
        int[] staticCounts;
        TestHost host = await RentAsync(cancellationToken);
        bool found = false;
        try
        {
            host.Page.StartCoverage();
            using (_options.Timings?.Measure("discovery"))
            {
                discovered = await host.DiscoverAsync(cancellationToken);
            }

            staticHits = host.Page.StopCoverage();
            staticCounts = Counts(host.Page, staticHits);
            found = true;
        }
        finally
        {
            await ReturnAsync(host, found);
        }

        Tests = discovered.ToDictionary(t => t.Id, StringComparer.Ordinal);
        _classes?.Learn(discovered);
        DiscoveredTest[] selected = Select(discovered);
        int discoveredCount = _options.TestFilter is null ? 0 : discovered.Count;
        if (selected.Length == 0)
        {
            return new CoverageResult([], staticHits, staticCounts) { Discovered = discoveredCount };
        }

        // Start every host now, so the CPU they use running the batches is measured over the same window for each.
        await WarmUpAsync(cancellationToken);
        var window = new CpuWindow(HostProcessIds(), _time, _platforms.CpuTime);
        Array.Sort(selected, static (a, b) =>
        {
            int byName = string.Compare(a.FullyQualifiedName, b.FullyQualifiedName, StringComparison.Ordinal);
            return byName != 0 ? byName : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        });
        // A request can cost time in proportion to the whole suite (the framework finds every test again), filtered or not.
        int size = Math.Max(1, _options.CoverageBatchSize ?? CoverageBatchSizeFor(discovered.Count, RequestsAreCheap));
        DiscoveredTest[][] batches = [.. selected.Chunk(size)];
        var results = new CoverageBatch[batches.Length];
        int lanes = Math.Clamp(_options.Concurrency, 1, batches.Length);
        string source = Path.GetFileNameWithoutExtension(_options.TestApplicationPath);
        int done = 0;
        _options.CoverageProgress?.Invoke(new CoverageProgress(source, 0, selected.Length, discovered.Count));
        await Parallel.ForEachAsync(
            Enumerable.Range(0, lanes),
            new ParallelOptions { MaxDegreeOfParallelism = lanes, CancellationToken = cancellationToken },
            async (lane, token) =>
            {
                // Each host takes a fixed share of the batches, in order, instead of the next one waiting: a test can
                // reach other code after another test ran in its process, and that must not vary from run to run.
                TestHost laneHost = await RentAsync(token);
                bool ok = false;
                try
                {
                    for (int index = lane; index < batches.Length; index += lanes)
                    {
                        for (int lost = 0; ; lost++)
                        {
                            try
                            {
                                results[index] = await RunCoverageBatchAsync(laneHost, batches[index], token);
                                break;
                            }
                            catch (HostKilledException)
                            {
                                if (lost == MaxLost)
                                {
                                    throw _memory.NotEnough();
                                }

                                await ReturnAsync(laneHost, keep: false);
                                laneHost = await RentAsync(token);
                            }
                        }

                        if (results[index].HostLost)
                        {
                            await ReturnAsync(laneHost, keep: false);
                            laneHost = await RentAsync(token);
                        }

                        int now = Interlocked.Add(ref done, batches[index].Length);
                        _options.CoverageProgress?.Invoke(new CoverageProgress(source, now, selected.Length, discovered.Count));
                    }

                    ok = true;
                }
                finally
                {
                    await ReturnAsync(laneHost, ok);
                }
            });

        // What a request typically cost beyond its tests' own time: the framework's fixed cost per request.
        TimeSpan[] overheads = [.. results.Select(r => TimeSpan.FromTicks(Math.Max(0, r.Overhead.Ticks))).Order()];
        double? utilization = window.Utilization(HostProcessIds(), minimumRequests: batches.Length, hosts: _options.Concurrency);
        if (utilization is { } u)
        {
            _options.Timings?.Note("coverage request", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"hosts used {u * 100:F0}% of the machine's {Environment.ProcessorCount} cores"));
        }

        if (_classes is not null && utilization >= XunitThreads.BusyThreshold)
        {
            await LimitThreadsAsync();
        }

        TestCoverage[] covered = [.. results.SelectMany(r => r.Tests)];
        _baselines = covered.ToDictionary(t => t.TestId, t => t.Duration, StringComparer.Ordinal);
        _loopLimits = LoopLimits(covered, _options.MutantCount, _guardCounts);
        int[] processState = [.. results.SelectMany(r => r.ProcessStateMutantIds).Distinct().Order()];
        _keepsState = processState.Length > 0;
        _covered = covered;
        _onlyLater = [.. results.SelectMany(r => r.OnlyLater)];
        return new CoverageResult(await WithFingerprintsAsync(covered, discovered, staticHits), staticHits, staticCounts)
        {
            Discovered = discoveredCount,
            RunOverhead = overheads[overheads.Length / 2] is { Ticks: > 0 } overhead ? overhead : s_minOverhead,
            ProcessStateMutantIds = processState,
            HostCpuUtilization = utilization,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// A test that comes later in a warm process may use what an earlier one left there, and never run the code. So each test gets a process of
    /// its own here or, where that costs too much, each class. Where that costs more than it saves too, nothing is known.
    /// </remarks>
    public async Task<IReadOnlyDictionary<int, IReadOnlySet<string>>> FindTestsInNewProcessAsync(IReadOnlyCollection<int> mutantIds, CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        TestCoverage[] covered = _covered;
        var reached = covered.SelectMany(t => t.CoveredMutantIds).Distinct().ToDictionary(id => id, _ => new HashSet<string>(StringComparer.Ordinal));
        // What only runs with something left by an earlier test does not run in a new process.
        int[] ids = [.. mutantIds.Where(id => reached.ContainsKey(id) && !_onlyLater.Contains(id)).Distinct()];
        double worthRuns = ids.Length * ShareWorthSpending;
        if (worthRuns < 1 || covered.Length < 2)
        {
            return new Dictionary<int, IReadOnlySet<string>>();
        }

        // All tests in one process tell what can be saved, and the first one alone what a process costs.
        using RunTimings.Scope? scope = _options.Timings?.Measure("coverage in new processes");
        long began = _time.GetTimestamp();
        await HitsInNewProcessAsync([.. covered.Select(t => t.TestId)], cancellationToken);
        TimeSpan all = _time.GetElapsedTime(began);
        began = _time.GetTimestamp();
        int[]? firstHits = await HitsInNewProcessAsync([covered[0].TestId], cancellationToken);
        TimeSpan start = _time.GetElapsedTime(began) - covered[0].Duration;
        var testTime = TimeSpan.FromTicks(covered.Sum(t => t.Duration.Ticks));
        TimeSpan budget = (all - start) * worthRuns;
        string[][] groups = [.. covered.Select(t => new[] { t.TestId })];
        bool single = (start * groups.Length) + testTime <= budget;
        if (!single)
        {
            groups = [.. covered.GroupBy(t => Tests[t.TestId].ClassName ?? "", StringComparer.Ordinal).Select(g => g.Select(t => t.TestId).ToArray())];
            if (groups.Length < 2 || (start * groups.Length) + testTime > budget)
            {
                return new Dictionary<int, IReadOnlySet<string>>();
            }
        }

        foreach (TestCoverage test in covered)
        {
            foreach (int id in test.CoveredMutantIds)
            {
                reached[id].Add(test.TestId);
            }
        }

        var hits = new int[]?[groups.Length];
        long spent = 0;
        if (single)
        {
            hits[0] = firstHits;
        }

        await Parallel.ForEachAsync(
            Enumerable.Range(single ? 1 : 0, groups.Length - (single ? 1 : 0)),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _options.Concurrency), CancellationToken = cancellationToken },
            async (index, token) =>
            {
                // The estimate can be far off, with a costly fixture for example.
                if (Interlocked.Read(ref spent) < budget.Ticks)
                {
                    long from = _time.GetTimestamp();
                    hits[index] = await HitsInNewProcessAsync(groups[index], token);
                    Interlocked.Add(ref spent, _time.GetElapsedTime(from).Ticks);
                }
            });

        // Nothing is known about a test without hits, so it counts for every mutant.
        string[] unknown = [.. groups.Where((_, i) => hits[i] is null).SelectMany(g => g)];
        var known = ids.ToDictionary(id => id, id => reached[id]);
        foreach ((string[] group, int[]? own) in groups.Zip(hits))
        {
            foreach (int id in own ?? [])
            {
                if (known.TryGetValue(id, out HashSet<string>? tests))
                {
                    tests.UnionWith(group);
                }
            }
        }

        foreach (HashSet<string> tests in known.Values)
        {
            tests.UnionWith(unknown);
        }

        int[] counts = [.. known.Values.Select(t => t.Count).Order()];
        _options.Timings?.Note("coverage in new processes", string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{groups.Length} processes for {ids.Length} mutants; {unknown.Length} of {covered.Length} tests unknown; tests per mutant: median {counts[counts.Length / 2]}, mean {counts.Average():F0}"));
        return known.ToDictionary(k => k.Key, IReadOnlySet<string> (k) => k.Value);
    }

    /// <summary>The mutants that the tests reach in a process of their own; null when not all of them pass there.</summary>
    private async Task<int[]?> HitsInNewProcessAsync(string[] testIds, CancellationToken cancellationToken)
    {
        int[]? hits = null;
        await InNewProcessAsync(async host =>
        {
            host.Page.StartCoverage();
            HostRunResult run = await host.RunAsync(testIds, stopAtFirstFailure: false, KnownTimeout(BaselineOf(testIds), testIds.Length), cancellationToken);
            int[] own = host.Page.StopCoverage();
            hits = run.Tests.Count == testIds.Length && run.Tests.All(t => t.Outcome != TestOutcome.Failed) ? own : null;
        }, cancellationToken);
        return hits;
    }

    /// <summary>
    /// Gives each host fewer threads for the mutants. xUnit reads its settings when a process starts, so the warm hosts, all idle now, make
    /// place for new ones, which start when the first mutants need them.
    /// </summary>
    private async Task LimitThreadsAsync()
    {
        int threads = XunitThreads.For(Environment.ProcessorCount, _options.Concurrency);
        if (threads >= Environment.ProcessorCount || !XunitThreads.Limit(_sandboxApplication!, threads))
        {
            return;
        }

        await EndIdleHostsAsync().ConfigureAwait(false);
    }

    /// <summary>Ends every host, when all are idle.</summary>
    private async Task EndIdleHostsAsync()
    {
        var idle = new List<TestHost>();
        while (_idle.Reader.TryRead(out TestHost? host))
        {
            if (host is not null)
            {
                idle.Add(host);
            }
        }

        await Task.WhenAll(idle.Select(host => ReturnAsync(host, keep: false))).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the selected tests once, all in one request, with nothing active, and returns the counters of the page: what
    /// an assembly with coverage probes counted from the start of the process on. Null when no test is selected.
    /// </summary>
    internal async Task<int[]?> CountAsync(CancellationToken cancellationToken)
    {
        TestHost host = await RentAsync(cancellationToken);
        bool done = false;
        try
        {
            IReadOnlyList<DiscoveredTest> discovered = await host.DiscoverAsync(cancellationToken);
            string[] ids = [.. Select(discovered).Select(t => t.Id)];
            int[]? counts = null;
            if (ids is not [])
            {
                await host.RunAsync(ids, stopAtFirstFailure: false, BatchTimeout(_options.FirstRunTimeout, ids.Length), cancellationToken);
                counts = host.Page.ReadHitCounts();
            }

            done = true;
            return counts;
        }
        finally
        {
            await ReturnAsync(host, done);
        }
    }

    private DiscoveredTest[] Select(IEnumerable<DiscoveredTest> discovered) =>
        [.. discovered.Where(t => _options.TestFilter?.Matches(t.ToTestInfo()) != false && _options.LeaveOut?.Invoke(t) != true)];

    /// <summary>
    /// How often the code of each mutant may run in another mutant's tests before the run is taken for an endless loop: 100 times
    /// what all the tests together need. The floor is higher than that of a mutant's own hit limit, since the
    /// mutant can send the tests through code they do not reach otherwise. The guards' limits follow.
    /// </summary>
    internal static int[] LoopLimits(IEnumerable<TestCoverage> tests, int mutantCount, params long[] guards)
    {
        var totals = new long[mutantCount + 1];
        foreach (TestCoverage test in tests)
        {
            if (test.HitCounts is { } counts)
            {
                foreach ((int id, int count) in test.CoveredMutantIds.Zip(counts))
                {
                    totals[id] += count;
                }
            }
        }

        return [.. totals.Concat(guards).Select(t => (int)Math.Clamp(t * 100, 10_000, int.MaxValue))];
    }

    /// <summary>When to start looking for an endless loop: well after the tests should have ended. Null when their times are not known.</summary>
    internal TestHost.LoopWatch? LoopWatchFor(IReadOnlyList<string> testIds, bool secondLook = false)
    {
        if (_loopLimits is null)
        {
            return null;
        }

        var baseline = BaselineOf(testIds);
        return new TestHost.LoopWatch(TimeSpan.FromMilliseconds(250) + (3 * baseline), secondLook ? [.. _loopLimits.Select(SchedulerOptions.RaisedHitLimit)] : _loopLimits)
        {
            Patience = secondLook ? SchedulerOptions.LoopPatience(baseline) : TimeSpan.Zero,
            Memory = Interlocked.Read(ref _memoryLimit) is > 0 and var known ? known : MemoryLimit(0),
        };
    }

    /// <summary>The tests with a fingerprint of all that they can reach, now that it is known which mutants they did reach.</summary>
    private async Task<TestCoverage[]> WithFingerprintsAsync(TestCoverage[] covered, IReadOnlyList<DiscoveredTest> discovered, int[] staticHits)
    {
        if (_options.Dependencies is not { } reading || await reading is not { } dependencies)
        {
            return covered;
        }

        using RunTimings.Scope? scope = _options.Timings?.Measure("test dependencies");
        IEnumerable<string> FilesOf(IEnumerable<int> mutants) => mutants.Select(id => _options.MutantFiles.GetValueOrDefault(id)).OfType<string>().Distinct(StringComparer.Ordinal);
        // A batch shares its list of mutants.
        var files = new Dictionary<IReadOnlyList<int>, string[]>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<string?> fingerprints = dependencies.Fingerprints(
            [.. covered.Select(t => new TestName(Tests[t.TestId].ClassName, Tests[t.TestId].MethodName))],
            [.. discovered.Select(t => new TestName(t.ClassName, t.MethodName)).Distinct()],
            i => files.TryGetValue(covered[i].CoveredMutantIds, out string[]? known) ? known : files[covered[i].CoveredMutantIds] = [.. FilesOf(covered[i].CoveredMutantIds)],
            [.. FilesOf(staticHits)]);
        return [.. covered.Select((t, i) => t with { Fingerprint = fingerprints[i] is { } fingerprint ? fingerprint + _inputs : null })];
    }

    /// <summary>The limit of one test, and some room for each further test of the batch.</summary>
    internal static TimeSpan BatchTimeout(TimeSpan one, int tests) => one + (TimeSpan.FromSeconds(10) * (tests - 1));

    /// <summary>The limit of tests that took this long before: three times that, as the machine can be busier now, and never less than the usual limit.</summary>
    private TimeSpan KnownTimeout(TimeSpan before, int tests) => TimeSpan.FromTicks(Math.Max(BatchTimeout(_options.CoverageTimeout, tests).Ticks, 3 * before.Ticks));

    /// <summary>How long tests took in the coverage pass.</summary>
    private TimeSpan BaselineOf(IEnumerable<string> testIds) => TimeSpan.FromTicks(testIds.Sum(id => _baselines.GetValueOrDefault(id).Ticks));

    /// <summary>
    /// Stands in for a fixed cost too small to measure: tests that report no time of their own get their request's, and leave nothing over.
    /// Zero would mean that it was not measured, and a mutant's slow tests would then run together with the fast ones.
    /// </summary>
    private static readonly TimeSpan s_minOverhead = TimeSpan.FromMilliseconds(1);

    /// <summary>How long to wait at most for a word that a place in the pool is free before looking again.</summary>
    private static readonly TimeSpan s_lookAgain = TimeSpan.FromMilliseconds(250);

    private sealed record CoverageBatch(TestCoverage[] Tests, TimeSpan Overhead, int[] ProcessStateMutantIds, bool HostLost = false)
    {
        /// <summary>The mutants that the tests only reached the second time, with what the first time had left.</summary>
        public int[] OnlyLater { get; init; } = [];
    }

    private async Task<CoverageBatch> RunCoverageBatchAsync(TestHost host, DiscoveredTest[] batch, CancellationToken cancellationToken)
    {
        host.Page.StartCoverage();
        TimeSpan timeout = BatchTimeout(_options.FirstRunTimeout, batch.Length);
        Interlocked.Increment(ref _coverageRequests);
        string[] ids = [.. batch.Select(t => t.Id)];
        HostRunResult run = await RunBatchForTheFirstTimeAsync(host, batch, ids, timeout, cancellationToken);
        if (_classes is { } classes && run.Tests.Count < ids.Length && classes.ClassesOf(ids) != "")
        {
            // A test that is not found in the class it named: from now on it is looked for everywhere.
            classes.Forget(ids.Except(run.Tests.Select(t => t.Id)));
            host.Page.StartCoverage();
            run = await RunBatchForTheFirstTimeAsync(host, batch, ids, timeout, cancellationToken);
        }

        _options.Timings?.Add("coverage request", run.Elapsed);
        int[] hits = host.Page.StopCoverage();
        int[] counts = Counts(host.Page, hits);
        AddGuardCounts(host.Page);
        Dictionary<string, TestResult> byId = run.Tests.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var tests = new TestCoverage[batch.Length];
        TimeSpan testTime = TimeSpan.Zero;
        for (int i = 0; i < batch.Length; i++)
        {
            DiscoveredTest test = batch[i];
            TestResult? result = byId.GetValueOrDefault(test.Id);
            bool passed = result is { Outcome: TestOutcome.Passed or TestOutcome.Skipped };
            TimeSpan duration = result is { Duration.Ticks: > 0 } ? result.Duration : TimeSpan.FromTicks(run.Elapsed.Ticks / batch.Length);
            testTime += duration;
            tests[i] = new TestCoverage(test.Id, test.ReportName, passed, duration, hits, null, test.FilePath, i == 0 ? counts : null) { FailureMessage = passed ? null : result?.Message };
        }

        // Tests of a batch may run in parallel, so this undercounts the overhead rather than overstating it.
        TimeSpan overhead = run.Elapsed - testTime;
        if (hits.Length == 0)
        {
            return new CoverageBatch(tests, overhead, []);
        }

        // The same tests again, in the same host: code they now reach less often left something behind in the
        // process, code they reach only now found it (a cached entry), and a test that now fails only works in a fresh one.
        host.Page.StartCoverage();
        HostRunResult again;
        try
        {
            again = await RunBatchAsync(host, ids, KnownTimeout(run.Elapsed, batch.Length), cancellationToken);
        }
        catch (Exception ex) when (ex is HostTimeoutException or HostFailedException)
        {
            // They hang or crash the second time.
            return new CoverageBatch([.. tests.Select(t => t with { Repeatable = false })], overhead, [], HostLost: true);
        }

        int[] hitsAgain = host.Page.StopCoverage();
        int[] countsAgain = Counts(host.Page, hits);
        var failedAgain = again.Tests.Where(t => t.Outcome == TestOutcome.Failed).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < tests.Length; i++)
        {
            tests[i] = tests[i] with { Repeatable = !failedAgain.Contains(tests[i].TestId) };
        }

        // A test that broke off early reached less for that reason alone.
        // Where time or the scheduler decides how often code runs, only code no longer reached at all says something.
        int[] processState = failedAgain.Count > 0 ? [] : [.. hits.Where((_, i) => countsAgain[i] < (_options.HitCountsVary ? Math.Min(counts[i], 1) : counts[i]))];
        int[] reachedLater = failedAgain.Count > 0 || _options.HitCountsVary ? [] : [.. hitsAgain.Except(hits)];
        // Which test reaches it first depends on what shares its host, so without this a run could take it for not covered.
        int[] all = [.. hits, .. reachedLater];
        int[] allCounts = [.. counts, .. Counts(host.Page, reachedLater)];
        for (int i = 0; i < tests.Length; i++)
        {
            tests[i] = tests[i] with { CoveredMutantIds = all, HitCounts = i == 0 ? allCounts : null };
        }

        return new CoverageBatch(tests, overhead, [.. processState, .. reachedLater]) { OnlyLater = reachedLater };
    }

    /// <summary>Runs tests of the coverage pass; a <see cref="HostKilledException"/> tells a host that the system ended from one that crashed.</summary>
    private async Task<HostRunResult> RunBatchAsync(TestHost host, string[] ids, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            HostRunResult run = await host.RunAsync(ids, stopAtFirstFailure: false, timeout, cancellationToken);
            MemoryLimit(host.PeakMemory);
            return run;
        }
        catch (HostFailedException) when (_memory.LostOne())
        {
            throw new HostKilledException();
        }
    }

    /// <summary>As above for tests that never ran before. When they do not end, no run can go on, so the error names them.</summary>
    private async Task<HostRunResult> RunBatchForTheFirstTimeAsync(TestHost host, DiscoveredTest[] batch, string[] ids, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return await RunBatchAsync(host, ids, timeout, cancellationToken);
        }
        catch (HostTimeoutException ex)
        {
            string names = string.Join(", ", batch.Take(3).Select(t => t.ReportName)) + (batch.Length > 3 ? $" and {batch.Length - 3} more" : "");
            throw new HostFailedException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Without a mutant, {(batch.Length == 1 ? "this test" : "one of these tests")} did not end within {timeout.TotalSeconds:0} s: {names}. Make it end, or leave it out with --test-filter."), ex);
        }
    }

    /// <summary>The system ended a host because memory ran out: that says nothing about the tests.</summary>
    private sealed class HostKilledException : Exception;

    /// <summary>Runs the given tests with one mutant active in a warm host and stops at the first failure.</summary>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost: false, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Past the hit limit the runtime throws in the mutated code, which fails the test and stops the run; the page
    /// says why, so the mutant is a timeout, not a kill. The host stays warm: only the test's own call stack unwound.
    /// </remarks>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        JudgeAsync(mutantId, testIds, timeout, freshHost, hitLimit, secondLook: false, cancellationToken);

    /// <inheritdoc />
    public Task<MutantRunResult> LookAgainAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        JudgeAsync(mutantId, testIds, timeout, freshHost, hitLimit, secondLook: true, cancellationToken);

    /// <inheritdoc />
    public bool CanPause => true;

    /// <inheritdoc />
    public async Task<MutantRunResult> RunWithPausesAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, int hitLimit, bool original, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        await OffContext.Leave();
        return (await TryRunMutantOnceAsync(mutantId, [new TestStage(testIds, timeout)], freshHost: true, hitLimit, secondLook: false, cancellationToken, original ? Pauses.AtOriginal : Pauses.AtMutant))!.Result;
    }

    private async Task<MutantRunResult> JudgeAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, bool secondLook, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        await OffContext.Leave();
        freshHost |= _doubtful.GetValueOrDefault(mutantId);
        TestStage[] all = [new TestStage(testIds, timeout)];
        return ((freshHost ? null : await TryRunMutantAsync(mutantId, all, freshHost: false, hitLimit, secondLook, cancellationToken))
            ?? await RunInFreshHostAsync(mutantId, all, hitLimit, secondLook, cancellationToken)).Result;
    }

    /// <inheritdoc />
    public async Task<StagedRunResult> RunMutantInStagesAsync(int mutantId, IReadOnlyList<TestStage> stages, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stages);
        await OffContext.Leave();
        return await RunInFreshHostAsync(mutantId, stages, hitLimit, secondLook: false, cancellationToken);
    }

    /// <summary>
    /// Runs the mutant in a process of its own. A kill only counts when the killing test passes without the mutant after the same tests:
    /// they run in another order here than in the project, or only some of them do, and a test can depend on static state that another one
    /// changes. In a project with such a test, only the likely killers still run first. The rest is judged in the project's own order,
    /// which is also the only one it is known to be fast in.
    /// </summary>
    private async Task<StagedRunResult> RunInFreshHostAsync(int mutantId, IReadOnlyList<TestStage> stages, int hitLimit, bool secondLook, CancellationToken cancellationToken)
    {
        var elapsed = TimeSpan.Zero;
        var limit = TimeSpan.FromTicks(stages.Sum(s => s.Timeout.Ticks));
        var wanted = stages.SelectMany(s => s.TestIds).ToHashSet(StringComparer.Ordinal);
        string[] every = [.. Tests.Keys.Where(_baselines.ContainsKey)];
        if (every.Length == 0)
        {
            every = [.. wanted];
        }

        var extra = TimeSpan.FromTicks(3 * every.Where(t => !wanted.Contains(t)).Sum(t => _baselines[t].Ticks));
        IReadOnlyList<TestStage> first = _needOrder.IsEmpty ? stages : LikelyKillers(stages, wanted.Count);
        if (first.Count > 0)
        {
            StagedRunResult result = await RunAsync(first);
            if (result.Result is { Status: MutantStatus.Killed, KillingTestId: { } killer })
            {
                TestStage[] ran = [.. first.Take(result.StagesRun)];
                await FindOrderDependenceAsync(cancellationToken);

                if (_needOrder.IsEmpty)
                {
                    if (await PassesAfterAsync(killer, [.. ran.SelectMany(s => s.TestIds).Where(t => t != killer)], cancellationToken))
                    {
                        return result;
                    }
                }

                // Where one test depends on others, a longer or another list proves nothing: only this very order does.
                else if ((await FailuresWithoutMutantAsync(Until(killer, ran), cancellationToken)).Contains(killer))
                {
                    _needOrder.TryAdd(killer, true);
                }
                else
                {
                    // The test can still pass after the tests that come before it in the project, with this mutant too. To run them for each kill
                    // would cost more than it saves, so a few kills of each test speak for the others.
                    EarlyKills kills = _earlyKills.GetOrAdd(killer, _ => new EarlyKills());
                    int count = kills.Add(mutantId);
                    if (count is not (EarlyKills.Distrusted or 1 or 8 or 64))
                    {
                        return result;
                    }

                    if (count != EarlyKills.Distrusted && await JudgeInOrderAsync(new TestStage(every, limit + extra)) is { } inOrder)
                    {
                        if (inOrder.Result.Status != MutantStatus.Survived)
                        {
                            return result with { Result = result.Result with { Duration = elapsed } };
                        }

                        _needOrder.TryAdd(killer, true);
                        foreach (int earlier in kills.Distrust().Where(id => id != mutantId))
                        {
                            _doubtful[earlier] = true;
                        }

                        return inOrder;
                    }

                    _needOrder.TryAdd(killer, true);
                }
            }
            else if (result.Result.Status != MutantStatus.Survived || first.Sum(s => s.TestIds.Count) == wanted.Count)
            {
                return result;
            }
        }

        // Without the tests that do not reach the mutant a test can kill it that passes after them, as it does in the project. So a kill
        // with fewer tests only says that all of them have to run.
        if (wanted.Count < every.Length
            && await RunAsync([new TestStage([.. every.Where(wanted.Contains)], limit)]) is { Result.Status: not MutantStatus.Killed } fewer)
        {
            return fewer with { StagesRun = stages.Count };
        }

        if (await JudgeInOrderAsync(new TestStage(every, limit + extra)) is { } judged)
        {
            return judged;
        }

        // Some of the tests fail whatever happens, even in the project's own order: they say nothing about any mutant.
        IReadOnlySet<string> useless = await FailuresWithoutMutantAsync([new TestStage(every, default)], cancellationToken);
        string[] rest = [.. every.Where(t => wanted.Contains(t) && !useless.Contains(t))];
        return (rest.Length > 0 ? await JudgeInOrderAsync(new TestStage(rest, limit)) : null)
            ?? new StagedRunResult(new MutantRunResult(MutantStatus.Survived, null, elapsed, null), stages.Count, limit);

        async Task<StagedRunResult> RunAsync(IReadOnlyList<TestStage> own)
        {
            StagedRunResult result = (await TryRunMutantAsync(mutantId, own, freshHost: true, hitLimit, secondLook, cancellationToken))!;
            elapsed += result.Result.Duration;
            return result with { Result = result.Result with { Duration = elapsed }, StagesRun = Math.Min(result.StagesRun, stages.Count) };
        }

        // Null when a test killed the mutant that fails in this order anyway.
        async Task<StagedRunResult?> JudgeInOrderAsync(TestStage stage)
        {
            StagedRunResult result = await RunAsync([stage]);
            return result.Result is { Status: MutantStatus.Killed, KillingTestId: { } killer } && (await FailuresWithoutMutantAsync(Until(killer, [stage]), cancellationToken)).Contains(killer)
                ? null
                : result with { StagesRun = stages.Count };
        }
    }

    /// <summary>
    /// Runs every test once without a mutant, in about the order in which the mutants run them. That tells most of the projects with
    /// order-dependent tests from the others. A test counts only when it fails twice: one that fails now and then, or when the machine is
    /// busy, needs no order, and every survivor would be tested again because of it.
    /// </summary>
    private async Task FindOrderDependenceAsync(CancellationToken cancellationToken)
    {
        string[] fastestFirst = [.. _baselines.Where(t => Tests.ContainsKey(t.Key)).OrderBy(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Key)];
        if (fastestFirst.Length == 0)
        {
            return;
        }

        foreach (string test in await FailuresWithoutMutantAsync([new TestStage(fastestFirst, default)], cancellationToken, twice: true))
        {
            _needOrder.TryAdd(test, true);
        }
    }

    /// <summary>The first stages, up to a quarter of the tests, without the tests that need the project's own order.</summary>
    private IReadOnlyList<TestStage> LikelyKillers(IReadOnlyList<TestStage> stages, int tests)
    {
        int count = 0;
        return [.. stages
            .TakeWhile(s => (count += s.TestIds.Count) * 4 <= tests)
            .Select(s => s with { TestIds = [.. s.TestIds.Where(t => !_needOrder.ContainsKey(t))] })
            .Where(s => s.TestIds.Count > 0)];
    }

    /// <summary>
    /// Whether a test passes without a mutant in a fresh process after <paramref name="others"/>. What it passed after is remembered, so that a
    /// test that kills many mutants is checked again only when it comes after tests that are new to it. One that fails there twice needs the
    /// project's own order. One that fails once proves nothing, about the order or about a mutant.
    /// </summary>
    private async Task<bool> PassesAfterAsync(string test, string[] others, CancellationToken cancellationToken)
    {
        PassedAfter known = _passedAfter.GetOrAdd(test, _ => new PassedAfter());
        await known.Turn.WaitAsync(cancellationToken);
        try
        {
            if (known.Checked && known.Tests.IsSupersetOf(others))
            {
                return true;
            }

            string[] before = [.. known.Tests.Union(others, StringComparer.Ordinal)];
            TestStage[] stages = before.Length == 0 ? [new([test], default)] : [new(before, default), new([test], default)];
            if ((await RunWithoutMutantAsync(stages, cancellationToken)).Contains(test))
            {
                if ((await RunWithoutMutantAsync(stages, cancellationToken)).Contains(test))
                {
                    _needOrder.TryAdd(test, true);
                }

                return false;
            }

            known.Tests.UnionWith(before);
            known.Checked = true;
            return true;
        }
        finally
        {
            known.Turn.Release();
        }
    }

    /// <summary>The mutants that a test killed before the tests that come first in the project had run.</summary>
    private sealed class EarlyKills
    {
        /// <summary>What <see cref="Add"/> returns once the test is known to kill only in this order.</summary>
        public const int Distrusted = 0;

        private readonly List<int> _mutants = [];
        private bool _distrusted;

        /// <summary>Notes a kill, and returns how many there are now.</summary>
        public int Add(int mutantId)
        {
            lock (_mutants)
            {
                if (_distrusted)
                {
                    return Distrusted;
                }

                _mutants.Add(mutantId);
                return _mutants.Count;
            }
        }

        /// <summary>Ends the notes, and returns the mutants so far.</summary>
        public int[] Distrust()
        {
            lock (_mutants)
            {
                _distrusted = true;
                return [.. _mutants];
            }
        }
    }

    /// <summary>The tests that a test passed after, without a mutant.</summary>
    private sealed class PassedAfter
    {
        public SemaphoreSlim Turn { get; } = new(1);

        public HashSet<string> Tests { get; } = new(StringComparer.Ordinal);

        public bool Checked { get; set; }
    }

    /// <summary>
    /// What ran until the test had its result, in the same requests: a test that comes later cannot have changed it. On Microsoft.Testing.Platform
    /// a stage is one request, and nobody knows what ran before the test.
    /// </summary>
    private IReadOnlyList<TestStage> Until(string test, IReadOnlyList<TestStage> stages)
    {
        if (!_vsTest)
        {
            return stages;
        }

        string[][] parts = [.. stages.SelectMany(s => VsTestHost.Parts([.. s.TestIds]))];
        return [.. parts.Take(Array.FindIndex(parts, p => p.Contains(test)) + 1).Select(p => new TestStage(p, default))];
    }

    /// <summary>
    /// The tests that fail without a mutant when <paramref name="stages"/> run together in a fresh process. Each list runs once, or with
    /// <paramref name="twice"/> again when a test failed, and then only those count that failed both times.
    /// </summary>
    private async Task<IReadOnlySet<string>> FailuresWithoutMutantAsync(IReadOnlyList<TestStage> stages, CancellationToken cancellationToken, bool twice = false)
    {
        string key = (twice ? "twice\n\n" : "") + string.Join("\n\n", stages.Select(s => string.Join('\n', s.TestIds)));
        Lazy<Task<IReadOnlySet<string>>> run = _failuresTogether.GetOrAdd(key, _ => new Lazy<Task<IReadOnlySet<string>>>(RunAsync));
        try
        {
            return await run.Value;
        }
        catch
        {
            _failuresTogether.TryRemove(key, out _);
            throw;
        }

        async Task<IReadOnlySet<string>> RunAsync()
        {
            if (!twice)
            {
                return await RunWithoutMutantAsync(stages, cancellationToken);
            }

            IReadOnlySet<string> failed = await FailuresWithoutMutantAsync(stages, cancellationToken);
            return failed.Count == 0 ? failed : failed.Intersect(await RunWithoutMutantAsync(stages, cancellationToken), StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>The tests that fail without a mutant when the stages run one after the other in a fresh process.</summary>
    private async Task<IReadOnlySet<string>> RunWithoutMutantAsync(IReadOnlyList<TestStage> stages, CancellationToken cancellationToken)
    {
        var failed = new HashSet<string>(StringComparer.Ordinal);
        // A process that ends or hangs says nothing about the tests that did not come to an end, so their kills stand.
        await InNewProcessAsync(async host =>
        {
            foreach (TestStage stage in stages)
            {
                HostRunResult run = await host.RunAsync(stage.TestIds, stopAtFirstFailure: false, KnownTimeout(BaselineOf(stage.TestIds), 1), cancellationToken);
                failed.UnionWith(run.Tests.Where(t => t.Outcome == TestOutcome.Failed).Select(t => t.Id));
            }
        }, cancellationToken);
        return failed;
    }

    /// <summary>Uses a new process without a mutant, in a place of the pool, and ends it. A process that does not start, ends or hangs is no error.</summary>
    private async Task InNewProcessAsync(Func<TestHost, Task> use, CancellationToken cancellationToken)
    {
        TestHost? pooled = await RentAsync(startWhenNoneIdle: false, cancellationToken);
        TestHost? host = null;
        try
        {
            host = await StartHostAsync(reserved: false, track: false, activeMutant: 0, hitLimit: 0, cancellationToken);
            await use(host);
        }
        catch (Exception ex) when (ex is HostTimeoutException or HostFailedException)
        {
        }
        finally
        {
            if (host is not null)
            {
                await host.DisposeAsync();
                _memory.Ended(host.ProcessId);
            }

            if (pooled is not null)
            {
                await ReturnAsync(pooled, keep: true);
            }
            else
            {
                ReturnSlot();
            }
        }
    }

    /// <summary>
    /// Whether a test that failed in a host fails there again with the same mutant; null when the host did not survive that. An earlier mutant
    /// can leave something behind that only the next test meets, such as a dirty object in a pool: that test fails once, and by the time
    /// the host is checked the trace is gone. Only projects with code that runs less often the second time have such a place to leave it in;
    /// in all others this would only cost time.
    /// </summary>
    private static async Task<bool?> FailsAgainAsync(TestHost host, int mutantId, string testId, TimeSpan timeout, int hitLimit, CancellationToken cancellationToken)
    {
        host.Page.Activate(mutantId, hitLimit);
        try
        {
            HostRunResult run = await host.RunAsync([testId], stopAtFirstFailure: true, timeout, cancellationToken);
            host.Page.ActiveMutant = 0;
            return run.Tests.Any(t => t.Outcome == TestOutcome.Failed);
        }
        catch (Exception ex) when (ex is HostTimeoutException or HostFailedException)
        {
            // Its page can be gone with it, so there is nothing to switch off.
            return null;
        }
    }

    /// <summary>
    /// Whether tests that failed with a mutant active pass in the same host once the mutant is off. When they do not,
    /// the host is broken (an earlier mutant left bad state in the process), and the failures prove nothing.
    /// </summary>
    private async Task<bool> PassWithoutMutantAsync(TestHost host, string[] testIds, CancellationToken cancellationToken)
    {
        try
        {
            HostRunResult run = await host.RunAsync(testIds, stopAtFirstFailure: false, KnownTimeout(BaselineOf(testIds), 1), cancellationToken);
            return run.Tests.Count == testIds.Length && run.Tests.All(t => t.Outcome is TestOutcome.Passed or TestOutcome.Skipped);
        }
        catch (Exception ex) when (ex is HostTimeoutException or HostFailedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs a host's killing tests so far without a mutant. False when the host is broken and must be replaced: every
    /// verdict since the last check is then in doubt, survivors too, since a broken host can hide a mutant as well.
    /// </summary>
    private async Task<bool> CheckHostAsync(TestHost host, CancellationToken cancellationToken)
    {
        // Only the holder of the host changes the list, but UncheckedVerdicts reads it at any time.
        string[] killers = [.. host.Unchecked.Select(u => u.KillingTestId).OfType<string>().Distinct(StringComparer.Ordinal)];
        bool sound = killers.Length == 0 || await PassWithoutMutantAsync(host, killers, cancellationToken);
        if (!sound)
        {
            foreach ((int mutantId, _) in host.Unchecked)
            {
                _doubtful[mutantId] = true;
            }
        }

        lock (host.Unchecked)
        {
            host.Unchecked.Clear();
        }

        return sound;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        var idle = new List<TestHost>();
        while (_idle.Reader.TryRead(out TestHost? host))
        {
            if (host is not null)
            {
                idle.Add(host);
            }
        }

        await Task.WhenAll(idle.Select(async host =>
            await ReturnAsync(host, await CheckHostAsync(host, cancellationToken))));
        if (_keepsState && !(_survivedWarm.IsEmpty && _doubtful.IsEmpty))
        {
            await FindOrderDependenceAsync(cancellationToken);
        }

        // Static state that makes one test fail after another can also hide a mutant: what an earlier test set up in the process stays,
        // and the mutated code changes nothing any more. A verdict that is in doubt for another reason must not end that way either.
        if (!_needOrder.IsEmpty)
        {
            foreach (int mutantId in _survivedWarm.Keys.Concat(_doubtful.Keys))
            {
                _doubtful[mutantId] = true;
            }
        }

        return [.. _doubtful.Keys.Order()];
    }

    /// <inheritdoc />
    public IReadOnlyCollection<int> UncheckedVerdicts
    {
        get
        {
            // The hosts first: a verdict that moves on from one is then found among the doubtful.
            var ids = new HashSet<int>();
            lock (_lock)
            {
                foreach (TestHost host in _all)
                {
                    lock (host.Unchecked)
                    {
                        ids.UnionWith(host.Unchecked.Select(u => u.MutantId));
                    }
                }
            }

            ids.UnionWith(_doubtful.Keys);
            if (!_needOrder.IsEmpty)
            {
                ids.UnionWith(_survivedWarm.Keys);
            }

            return ids;
        }
    }

    /// <summary>
    /// A test that killed a mutant and passes later in the same host, with another mutant, shows what a check would: the host was sound. A
    /// host that a mutant hangs or ends cannot be checked any more, and every kill still open then costs another run.
    /// </summary>
    internal static void Confirm(TestHost host, IReadOnlyList<TestResult> later)
    {
        lock (host.Unchecked)
        {
            if (!host.Unchecked.Exists(u => u.KillingTestId is not null))
            {
                return;
            }

            var passed = later.Where(t => t.Outcome == TestOutcome.Passed).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            host.Unchecked.RemoveAll(u => u.KillingTestId is { } killer && passed.Contains(killer));
            if (!host.Unchecked.Exists(u => u.KillingTestId is not null))
            {
                host.Unchecked.Clear();
            }
        }
    }

    private static void Judged(TestHost host, int mutantId, string? killingTestId)
    {
        lock (host.Unchecked)
        {
            host.Unchecked.Add((mutantId, killingTestId));
        }
    }

    /// <summary>
    /// <see cref="TryRunMutantOnceAsync"/>, again when the system ended the host because memory ran out: that says nothing about the
    /// mutant. Fewer hosts run by then, for a while. A host that failed for another reason gets one more try, in a fresh process: now and
    /// then one fails for no reason of the mutant's, but not twice.
    /// </summary>
    private async Task<StagedRunResult?> TryRunMutantAsync(int mutantId, IReadOnlyList<TestStage> stages, bool freshHost, int hitLimit, bool secondLook, CancellationToken cancellationToken)
    {
        bool failedBefore = false;
        for (int lost = 0; lost < MaxLost; lost++)
        {
            StagedRunResult? result = await TryRunMutantOnceAsync(mutantId, stages, freshHost || failedBefore, hitLimit, secondLook, cancellationToken);
            bool failed = result is { Result.Status: MutantStatus.RuntimeError };
            if (failed && _memory.LostOne())
            {
                continue;
            }

            if (!failed || failedBefore)
            {
                Volatile.Write(ref _lostInARow, 0);
                return failed ? await FindFailureBesideCrashAsync(mutantId, stages, result!, hitLimit, secondLook, cancellationToken) : result;
            }

            failedBefore = true;
            lost--;
        }

        // One mutant can fill any memory. When the next ones cannot run either, it is the machine.
        return Interlocked.Increment(ref _lostInARow) < MaxLostInARow
            ? new StagedRunResult(new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero, OutOfMemoryReason), stages.Count, stages[^1].Timeout)
            : throw _memory.NotEnough();
    }

    /// <summary>
    /// With some mutants one test ends the process and another one just fails. Which of the two comes first is chance, so after a crash the tests
    /// run one at a time, without those that end the process, until one fails that passes without the mutant.
    /// </summary>
    private async Task<StagedRunResult> FindFailureBesideCrashAsync(int mutantId, IReadOnlyList<TestStage> stages, StagedRunResult crashed, int hitLimit, bool secondLook, CancellationToken cancellationToken)
    {
        TestStage[] left = [.. stages.SelectMany(s => s.TestIds.Select(t => new TestStage([t], s.Timeout)))];
        int tests = left.Length;
        TimeSpan elapsed = crashed.Result.Duration;
        for (int crashes = 0; crashes < MaxCrashes && left.Length > 0 && tests > 1; crashes++)
        {
            StagedRunResult result = (await TryRunMutantOnceAsync(mutantId, left, freshHost: true, hitLimit, secondLook, cancellationToken))!;
            elapsed += result.Result.Duration;
            if (result.Result is { Status: MutantStatus.Killed, KillingTestId: { } killer } && await PassesAfterAsync(killer, [], cancellationToken))
            {
                return result with { Result = result.Result with { Duration = elapsed }, StagesRun = stages.Count };
            }

            if (result.Result.Status is not (MutantStatus.RuntimeError or MutantStatus.Killed))
            {
                break;
            }

            left = left[Math.Max(1, result.StagesRun)..];
        }

        return crashed with { Result = crashed.Result with { Duration = elapsed } };
    }

    /// <summary>One try at a mutant, all stages in the same host; null when a warm host cannot tell: it fails the killing test without the mutant too, or it crashed.</summary>
    private async Task<StagedRunResult?> TryRunMutantOnceAsync(int mutantId, IReadOnlyList<TestStage> stages, bool freshHost, int hitLimit, bool secondLook, CancellationToken cancellationToken, Pauses pauses = Pauses.None)
    {
        int ran = 0;
        TimeSpan elapsed = TimeSpan.Zero;
        TimeSpan timeout = stages[0].Timeout;
        // A fresh host still takes a pool slot, so at most Concurrency test processes run at once. Without an idle host in it the slot
        // stays empty: a warm host that only waits is not worth its start.
        TestHost? pooled = await RentAsync(startWhenNoneIdle: !freshHost, cancellationToken);
        TestHost? started = null;
        TestHost host = pooled!;
        bool keep = true;
        bool usedBefore = false;
        try
        {
            if (freshHost)
            {
                if (pooled is not null && _memory.ShouldEndIdle() && await CheckHostAsync(pooled, cancellationToken))
                {
                    // Two processes for one mutant are one too many. The slot stays taken until the fresh one is done.
                    lock (_lock)
                    {
                        _starting++;
                    }

                    TestHost idle = pooled;
                    pooled = null;
                    await ReturnAsync(idle, keep: false);
                }

                try
                {
                    host = started = await StartHostAsync(reserved: false, track: false, activeMutant: mutantId, hitLimit, cancellationToken, pauses);
                }
                catch (HostFailedException)
                {
                    // Static code runs when a test first touches its type, not at start-up, so this is not the mutant.
                    ran = 1;
                    return Verdict(MutantStatus.RuntimeError);
                }
            }
            else
            {
                usedBefore = host.RanMutant;
                host.RanMutant = true;
                host.Page.Activate(mutantId, hitLimit);
            }

            HostRunResult run;
            do
            {
                (IReadOnlyList<string> testIds, timeout) = stages[ran++];
                run = await host.RunAsync(testIds, stopAtFirstFailure: true, timeout, hitLimit > 0 && pauses == Pauses.None ? LoopWatchFor(testIds, secondLook) : null, cancellationToken);
                elapsed += run.Elapsed;
                host.Page.StopWatching();
                Confirm(host, run.Tests);
            }
            while (ran < stages.Count && run.StopReason == HitLimitCause.None && run.Tests.Count > 0 && run.Tests.All(t => t.Outcome != TestOutcome.Failed));

            keep = freshHost || host.IsReusable;
            host.Page.ActiveMutant = 0;
            if (run.StopReason != HitLimitCause.None)
            {
                return Verdict(MutantStatus.HitLimit, reason: StopReason(run.StopReason, hitLimit));
            }

            // Tests run in parallel, so which of several failures came first is chance: name the first by name.
            if (run.Tests.Where(t => t.Outcome == TestOutcome.Failed)
                .MinBy(t => (Tests.GetValueOrDefault(t.Id)?.ReportName, t.Id), s_byName) is { } failure)
            {
                if (!freshHost && keep)
                {
                    if (_keepsState && usedBefore && await FailsAgainAsync(host, mutantId, failure.Id, timeout, hitLimit, cancellationToken) is var again and not true)
                    {
                        keep = again == false && host.IsReusable;
                        return null;
                    }

                    // In such a project what an earlier test left behind can also make this one fail every time, and a later test can clean it up
                    // before the host is checked. So the kill is checked at once.
                    if (_doubtful.ContainsKey(mutantId) || (_keepsState && usedBefore))
                    {
                        if (!await PassWithoutMutantAsync(host, [failure.Id], cancellationToken))
                        {
                            // An earlier mutant (or this one) left the process broken. Judge this mutant in a clean one.
                            keep = false;
                            return null;
                        }
                    }

                    if (!_doubtful.ContainsKey(mutantId))
                    {
                        Judged(host, mutantId, failure.Id);
                        keep = host.Unchecked.Count(u => u.KillingTestId is not null) < KillsPerCheck || await CheckHostAsync(host, cancellationToken);
                    }
                }

                return Verdict(MutantStatus.Killed, failure.Id);
            }

            if (!freshHost && run.Tests.Count > 0)
            {
                Judged(host, mutantId, null);
                _survivedWarm.TryAdd(mutantId, true);
            }

            return Verdict(run.Tests.Count == 0 ? MutantStatus.RuntimeError : MutantStatus.Survived);
        }
        catch (HostTimeoutException ex)
        {
            keep = freshHost;
            elapsed += ex.Elapsed;
            // Its faster tests passed in this host before; that is no verdict to doubt when the host goes.
            lock (host.Unchecked)
            {
                host.Unchecked.RemoveAll(u => u.MutantId == mutantId);
            }

            if (ex.StopReason == HitLimitCause.Memory)
            {
                // What an earlier mutant left in a warm host counts too.
                return usedBefore ? null : Verdict(MutantStatus.HitLimit, reason: MutantRunResult.MemoryLimitReason);
            }

            // Code that swallows what the hit limit throws goes on until the time is up.
            return ex.StopReason != HitLimitCause.None
                ? Verdict(MutantStatus.HitLimit, reason: StopReason(ex.StopReason, hitLimit))
                : Verdict(MutantStatus.Timeout);
        }
        catch (OperationCanceledException)
        {
            // Its tests may still be running, with the mutant active.
            keep = freshHost;
            throw;
        }
        catch (HostFailedException)
        {
            keep = freshHost;
            // The exception the hit limit threw can take the host down (on a thread of the code's own, say).
            if (host.Page.HitLimitReached)
            {
                return Verdict(MutantStatus.HitLimit, reason: StopReason(host.Page.StopReason, hitLimit));
            }

            // Code without a guard that calls itself, through other methods for example. Endless recursion counts as such, whichever test
            // comes first: one that fails for another reason, or this one.
            if (!usedBefore && hitLimit > 0 && await host.StackOverflowedAsync())
            {
                return Verdict(MutantStatus.HitLimit, reason: MutantRunResult.EndlessRecursionReason);
            }

            // A thread that an earlier mutant left behind can end a warm host too, so only one of its own says that it was this mutant.
            return usedBefore ? null : Verdict(MutantStatus.RuntimeError);
        }
        finally
        {
            if (started is not null)
            {
                using (_options.Timings?.Measure("host stop"))
                {
                    await started.DisposeAsync();
                    _memory.Ended(started.ProcessId);
                }
            }

            if (pooled is not null)
            {
                await ReturnAsync(pooled, keep);
            }
            else
            {
                ReturnSlot();
            }
        }

        StagedRunResult Verdict(MutantStatus status, string? killer = null, string? reason = null) =>
            new(new MutantRunResult(status, killer, elapsed, reason), ran, timeout);
    }

    /// <summary>The memory limit of test hosts with a mutant, when one took <paramref name="peak"/> bytes without a mutant; it only rises.</summary>
    private long MemoryLimit(long peak)
    {
        if (peak > Interlocked.Read(ref _memoryPeak))
        {
            Interlocked.Exchange(ref _memoryPeak, peak);
        }
        else if (Interlocked.Read(ref _memoryLimit) is > 0 and var known)
        {
            return known;
        }

        long limit = HostMemory.LimitFor(Interlocked.Read(ref _memoryPeak));
        Interlocked.Exchange(ref _memoryLimit, limit);
        return limit;
    }

    private static string StopReason(HitLimitCause cause, int hitLimit) => cause switch
    {
        HitLimitCause.Stack => MutantRunResult.EndlessRecursionReason,
        HitLimitCause.Watch => MutantRunResult.EndlessLoopReason,
        HitLimitCause.Guard => MutantRunResult.LoopGuardReason,
        HitLimitCause.Memory => MutantRunResult.MemoryLimitReason,
        _ => MutantRunResult.HitLimitReason(hitLimit),
    };

    /// <summary>Starts hosts until <see cref="MtpTestRunnerOptions.Concurrency"/> are running, so the first mutants don't wait for start-up.</summary>
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        var starts = new List<Task<TestHost>>();
        while (await TryReserveAsync(_options.Concurrency, cancellationToken))
        {
            starts.Add(StartHostAsync(reserved: true, cancellationToken));
        }

        foreach (TestHost host in await Task.WhenAll(starts).ConfigureAwait(false))
        {
            _idle.Writer.TryWrite(host);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        TestHost[] hosts;
        lock (_lock)
        {
            hosts = [.. _all];
            _all.Clear();
        }

        _idle.Writer.TryComplete();
        await Task.WhenAll(hosts.Select(h => h.DisposeAsync().AsTask())).ConfigureAwait(false);
        Array.ForEach(hosts, h => _memory.Ended(h.ProcessId));

        // The sandbox and control pages are only for this run; left behind, each run's copy piles up.
        if (!_options.KeepWorkingDirectory)
        {
            TestSandbox.TryDeleteDirectory(_options.WorkingDirectory);
        }
    }

    private async Task<TestHost> RentAsync(CancellationToken cancellationToken) =>
        (await RentAsync(startWhenNoneIdle: true, cancellationToken))!;

    /// <summary>Gives up a slot that <see cref="RentAsync(bool, CancellationToken)"/> returned without a host.</summary>
    private void ReturnSlot()
    {
        lock (_lock)
        {
            _starting--;
        }

        _idle.Writer.TryWrite(null);
    }

    /// <summary>
    /// An idle host, or a new one while the pool may grow, or the next one returned. Without <paramref name="startWhenNoneIdle"/>,
    /// null in place of the new one: the caller has the slot and gives it back with <see cref="ReturnSlot"/>.
    /// </summary>
    private async Task<TestHost?> RentAsync(bool startWhenNoneIdle, CancellationToken cancellationToken)
    {
        while (_idle.Reader.TryRead(out TestHost? idle))
        {
            if (idle is not null)
            {
                return idle;
            }
        }

        int most = Math.Max(_options.Concurrency, _options.MaxConcurrency ?? 0);
        Task<bool>? returnedOne = null;
        while (true)
        {
            if (startWhenNoneIdle && await TryReserveAsync(most, cancellationToken))
            {
                return await StartHostAsync(reserved: true, cancellationToken);
            }

            if (!startWhenNoneIdle && TryTakeSlot(most, out _))
            {
                return null;
            }

            // Not every place that comes free is announced: a start that memory did not allow gives its place back without a word, and
            // memory itself comes back that way. So look again now and then, or the last ones to wait could wait forever.
            returnedOne ??= _idle.Reader.WaitToReadAsync(cancellationToken).AsTask();
            await Task.WhenAny(returnedOne, Task.Delay(s_lookAgain, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (!returnedOne.IsCompleted)
            {
                continue;
            }

            if (!await returnedOne)
            {
                throw new ChannelClosedException();
            }

            returnedOne = null;
            if (_idle.Reader.TryRead(out TestHost? returned) && returned is not null)
            {
                return returned;
            }
        }
    }

    /// <summary>Takes a place in the pool when it has fewer than <paramref name="most"/>.</summary>
    private bool TryTakeSlot(int most, out bool first)
    {
        lock (_lock)
        {
            first = _all.Count + _starting == 0;
            if (_all.Count + _starting >= most)
            {
                return false;
            }

            _starting++;
            return true;
        }
    }

    /// <summary>Takes a place in the pool for a new host when it has one left and the memory allows it. A pool without a host always gets one.</summary>
    private async Task<bool> TryReserveAsync(int most, CancellationToken cancellationToken)
    {
        if (!TryTakeSlot(most, out bool first))
        {
            return false;
        }

        bool allowed = false;
        try
        {
            return allowed = await _memory.MayStartAsync(first, cancellationToken);
        }
        finally
        {
            if (!allowed)
            {
                lock (_lock)
                {
                    _starting--;
                }
            }
        }
    }

    /// <summary>Ends an idle host, for a test project that has none; false when there is none here.</summary>
    private async Task<bool> EndIdleAsync()
    {
        while (_idle.Reader.TryRead(out TestHost? host))
        {
            if (host is not null)
            {
                await CheckHostAsync(host, CancellationToken.None);
                await ReturnAsync(host, keep: false);
                return true;
            }
        }

        return false;
    }

    private int[] HostProcessIds()
    {
        lock (_lock)
        {
            return [.. _all.Select(h => h.ProcessId)];
        }
    }

    private async Task ReturnAsync(TestHost host, bool keep)
    {
        if (keep && !_memory.ShouldEndIdle())
        {
            _idle.Writer.TryWrite(host);
            return;
        }

        if (keep)
        {
            await CheckHostAsync(host, CancellationToken.None);
        }

        // Nobody can tell any more whether the host was sound for these.
        foreach ((int mutantId, _) in host.Unchecked)
        {
            _doubtful.TryAdd(mutantId, false);
        }

        lock (_lock)
        {
            _all.Remove(host);
        }

        _idle.Writer.TryWrite(null);

        // One that did not stop in time is still busy with its tests: asking it to exit would only add a wait.
        using (_options.Timings?.Measure("host stop"))
        {
            await (host.IsReusable ? host.DisposeAsync().AsTask() : host.KillAsync());
            _memory.Ended(host.ProcessId);
        }
    }

    private void AddGuardCounts(ControlPage page)
    {
        int[] counts = page.ReadHitCounts();
        lock (_lock)
        {
            for (int i = 0; i < _guardCounts.Length; i++)
            {
                _guardCounts[i] += counts[_options.MutantCount + 1 + i];
            }
        }
    }

    /// <summary>How many times each of <paramref name="ids"/> was reached, read from the page after the capture stopped.</summary>
    private static int[] Counts(ControlPage page, int[] ids)
    {
        int[] counts = page.ReadHitCounts();
        return [.. ids.Select(id => counts[id])];
    }

    private async Task<TestHost> StartHostAsync(bool reserved, CancellationToken cancellationToken) =>
        await StartHostAsync(reserved, track: true, activeMutant: 0, hitLimit: 0, cancellationToken).ConfigureAwait(false);

    private async Task<TestHost> StartHostAsync(bool reserved, bool track, int activeMutant, int hitLimit, CancellationToken cancellationToken, Pauses pauses = Pauses.None)
    {
        bool runs = false;
        if (!reserved)
        {
            _memory.Starting();
        }

        try
        {
            string application = PrepareSandbox();
            int number = Interlocked.Increment(ref _nextPage);
            ControlPage page = ControlPage.Create(Path.Combine(_options.WorkingDirectory, "control", $"host-{number}.ctl"), _options.MutantCount, _slots);
            // Set before the process starts, so static initialization already sees the mutant.
            page.Activate(activeMutant, hitLimit, pauses);
            TestHost host;
            using (_options.Timings?.Measure(track ? "host start" : "host start (fresh)"))
            {
                host = await StartPlatformHostAsync(application, page, activeMutant, hitLimit, pauses, cancellationToken).ConfigureAwait(false);
            }

            runs = true;
            _memory.Started(host.ProcessId);
            host.Classes = _classes;
            host.NUnit = _nunit;
            if (track)
            {
                lock (_lock)
                {
                    _all.Add(host);
                }
            }

            return host;
        }
        finally
        {
            if (!runs)
            {
                _memory.Failed();
            }

            if (reserved)
            {
                lock (_lock)
                {
                    _starting--;
                }
            }
        }
    }

    /// <summary>
    /// Starts a host on the platform the test project uses. A project that fails to start in MTP server mode but has
    /// VSTest's host in its output is run through that instead, for the rest of the run.
    /// </summary>
    private async Task<TestHost> StartPlatformHostAsync(string application, ControlPage page, int activeMutant, int hitLimit, Pauses pauses, CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        if (!_vsTest)
        {
            try
            {
                TestHost host = await _platforms.StartMtpAsync(application, page, _options.RunSettings, cancellationToken);
                _mtpStarted = true;
                return host;
            }
            catch (HostFailedException) when (!_mtpStarted && _platforms.HasVsTestHost(application))
            {
                _vsTest = true;
                // The failed start took the page with it.
                page = ControlPage.Create(page.Path, _options.MutantCount, _slots);
                page.Activate(activeMutant, hitLimit, pauses);
            }
        }

        return await _platforms.StartVsTestAsync(application, page, _vsTestCases, _options.RunSettings, cancellationToken);
    }

    private string PrepareSandbox()
    {
        lock (_lock)
        {
            if (_sandboxApplication is not null)
            {
                return _sandboxApplication;
            }

            string[] mutated = [.. new[] { _options.MutatedAssemblyPath }.OfType<string>(), .. _options.MutatedAssemblyPaths];
            SandboxStats stats;
            using (_options.Timings?.Measure("sandbox copy"))
            {
                _sandboxApplication = TestSandbox.Create(_options.TestApplicationPath, mutated, _options.WorkingDirectory, out stats);
            }

            _options.Timings?.Note("sandbox copy", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{stats.LinkedFiles} files linked ({stats.LinkedBytes / 1048576.0:F1} MB), {stats.CopiedFiles} copied ({stats.CopiedBytes / 1048576.0:F1} MB)"));
            Sandbox = stats;
            _slots = _options.MutantCount;
            _inputs = "";
            string folder = Path.GetDirectoryName(_sandboxApplication)!;
            string[] copies = [.. mutated.Where(m => File.Exists(Path.Combine(folder, Path.GetFileName(m))))];
            _optimized = _optimize && copies.Any(SandboxAssembly.IsNotOptimized);
            using (_options.Timings?.Measure("guards"))
            {
                if (_options.Guards is { } guards)
                {
                    Parallel.ForEach(copies, m => guards.Add(m, Path.Combine(folder, Path.GetFileName(m)), _optimize));
                    _slots = guards.Slots;
                    _guardCounts = new long[_slots - _options.MutantCount];
                }
                else if (_optimize)
                {
                    Parallel.ForEach(copies, m => SandboxAssembly.TryRewrite(Path.Combine(folder, Path.GetFileName(m)), SandboxAssembly.Optimize));
                }
            }

            if (_options.PropertySeed is { } seed
                && PropertyTestInputs.Fix(Path.GetDirectoryName(_sandboxApplication)!, seed) is { } inputs
                && inputs.Fixed.Count + inputs.Unsupported.Count > 0)
            {
                _inputs = inputs.Fixed.Count > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"|seed={seed}") : "";
                _options.PropertyInputsFixed?.Invoke(inputs);
            }

            if (_options.PlaywrightTimeout is { } timeout
                && PlaywrightTimeouts.Shorten(Path.GetDirectoryName(_sandboxApplication)!, timeout) is var result and not PlaywrightTimeoutsResult.NotUsed)
            {
                _inputs += result == PlaywrightTimeoutsResult.Shortened
                    ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"|playwright={timeout.TotalMilliseconds}")
                    : "";
                _options.PlaywrightTimeoutSet?.Invoke(result);
            }

            _inputs += _options.RunSettings is { } settings ? $"|runsettings={settings.Fingerprint}" : "";
            _vsTest = _platforms.IsVsTestProject(_sandboxApplication);
            if (!_vsTest && XunitClassSelection.Enable(Path.GetDirectoryName(_sandboxApplication)!))
            {
                _classes = new XunitClassSelection();
            }

            _nunit = _vsTest && NUnitSelection.Enable(folder) ? new NUnitSelection() : null;

            if (_options.Precompiler is { } precompiler)
            {
                int count;
                using (_options.Timings?.Measure("precompile"))
                {
                    count = precompiler.Compile(_sandboxApplication);
                }

                _options.Timings?.Note("precompile", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count} assemblies"));
            }

            Directory.CreateDirectory(Path.Combine(_options.WorkingDirectory, "control"));
            return _sandboxApplication;
        }
    }
}
