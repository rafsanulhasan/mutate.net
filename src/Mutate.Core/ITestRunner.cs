namespace MutateNet.Core;

/// <summary>
/// Drives one test platform. Implemented in milestone 2 (warm Microsoft.Testing.Platform hosts in server mode);
/// the shape is fixed now so the scheduler and the language modules can be written against it.
/// </summary>
public interface ITestRunner : IAsyncDisposable
{
    /// <summary>Runs every test once with no mutant active and records which mutants each test reaches.</summary>
    Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs the given tests with one mutant active and stops at the first failure. With
    /// <paramref name="freshHost"/>, the mutant is active from the moment a new test process starts, so code that
    /// runs once per process (static constructors and initializers) sees it.
    /// </summary>
    Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="RunMutantAsync(int, IReadOnlyList{string}, TimeSpan, bool, CancellationToken)"/>, with a hit
    /// limit: once the active mutant's code is reached more than <paramref name="hitLimit"/> times, the run stops and
    /// the mutant is a <see cref="MutantStatus.HitLimit"/> at once, without waiting for <paramref name="timeout"/>
    /// (a mutant that makes a loop endless). 0 means no limit. Runners that cannot count hits ignore it.
    /// </summary>
    Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, cancellationToken);

    /// <summary>
    /// Runs the tests again on a mutant that a limit stopped, with the higher limits of <see cref="SecondLook"/>. A runner with limits of its
    /// own raises them too.
    /// </summary>
    Task<MutantRunResult> LookAgainAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit, cancellationToken);

    /// <summary>Whether <see cref="RunWithPausesAsync"/> does anything.</summary>
    bool CanPause => false;

    /// <summary>
    /// Runs the tests in a fresh process in which every thread pauses where the mutant is (<see cref="PausedLook"/>). With
    /// <paramref name="original"/> the pauses are the same but the original code runs, to see whether the tests stand them.
    /// </summary>
    Task<MutantRunResult> RunWithPausesAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, int hitLimit, bool original, CancellationToken cancellationToken) =>
        Task.FromResult(new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero));

    /// <summary>
    /// After the coverage pass, for mutants in code that runs once per process or fills state the process keeps: the tests that reach each of
    /// them when they are the first in a process. Any other test does not depend on such a mutant, whatever ran before it. A mutant that
    /// is not in the answer needs every test; the default knows nothing about any.
    /// </summary>
    Task<IReadOnlyDictionary<int, IReadOnlySet<string>>> FindTestsInNewProcessAsync(IReadOnlyCollection<int> mutantIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, IReadOnlySet<string>>>(new Dictionary<int, IReadOnlySet<string>>());

    /// <summary>
    /// Runs one mutant in one fresh process, stage by stage: the tests of the next stage only when every test so far
    /// passed. The mutant stays active, and its hits count on, from the start of the process to its end, so the verdict is that of a
    /// single request with all the tests. Runners that cannot keep a process for several requests run them all in one.
    /// </summary>
    async Task<StagedRunResult> RunMutantInStagesAsync(int mutantId, IReadOnlyList<TestStage> stages, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stages);
        TimeSpan timeout = stages.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Timeout);
        MutantRunResult result = await RunMutantAsync(mutantId, [.. stages.SelectMany(s => s.TestIds)], timeout, freshHost: true, hitLimit, cancellationToken).ConfigureAwait(false);
        return new StagedRunResult(result, stages.Count, timeout);
    }

    /// <summary>Runs the given tests with one mutant active in a warm host and stops at the first failure.</summary>
    Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost: false, cancellationToken);

    /// <summary>
    /// Called when every mutant has run: finishes checking that the killing tests pass without a mutant, and returns
    /// the mutants whose verdict is in doubt because the process they ran in turned out to be broken. The scheduler runs
    /// those again, and the runner then judges each one on its own.
    /// </summary>
    Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<int>>([]);

    /// <summary>
    /// The mutants with a verdict that <see cref="FindDoubtfulVerdictsAsync"/> would still have to check, or has found in
    /// doubt. May be read while mutants run.
    /// </summary>
    IReadOnlyCollection<int> UncheckedVerdicts => [];
}

/// <summary>Per-test results of the coverage pass.</summary>
/// <param name="Tests">Every test that ran.</param>
/// <param name="StaticMutantIds">
/// Mutants reached outside any test (while the host loaded or discovered tests). They are not attributed to
/// one test, so every test must run against them.
/// </param>
/// <param name="StaticHitCounts">
/// How many times each of <see cref="StaticMutantIds"/> was reached, in the same order, when the runner counts hits;
/// otherwise null.
/// </param>
public sealed record CoverageResult(IReadOnlyList<TestCoverage> Tests, IReadOnlyList<int> StaticMutantIds, IReadOnlyList<int>? StaticHitCounts = null)
{
    /// <summary>
    /// How many tests the runner found before a test filter chose <see cref="Tests"/>; 0 when no filter applied.
    /// When it is above 0 and no test is left, the filter matched nothing.
    /// </summary>
    public int Discovered { get; init; }

    /// <summary>
    /// The fixed cost of one test run request, beyond the tests' own time (a framework that finds every test again for
    /// each request pays it each time). Added to each mutant's time limit; zero when the runner does not measure it.
    /// </summary>
    public TimeSpan RunOverhead { get; init; }

    /// <summary>
    /// Mutants in code that did less when the same tests ran again in the same process: it fills a cache, a
    /// <see cref="Lazy{T}"/> or other state that outlives a test. A process that already holds that state may never run
    /// the mutant, and one that fills it while the mutant is active keeps the mutated value for later mutants, so each
    /// of these runs every test in a fresh process. Which test reaches such code first is chance.
    /// Also mutants in code that only ran the second time, such as what returns a cached entry.
    /// </summary>
    public IReadOnlyCollection<int> ProcessStateMutantIds { get; init; } = [];

    /// <summary>
    /// The share of the machine's logical cores (0 to 1) the runner's test hosts kept busy during the coverage pass;
    /// null when the runner does not measure it. Well below 1, the hosts mostly wait, and more of them at once finish
    /// sooner (see <see cref="SchedulerOptions.MaxConcurrency"/>).
    /// </summary>
    public double? HostCpuUtilization { get; init; }
}

/// <summary>Progress of a coverage pass, reported while it runs.</summary>
/// <param name="Source">What is running: the test project or application.</param>
/// <param name="Done">Tests run so far.</param>
/// <param name="Total">Tests to run.</param>
/// <param name="Discovered">Tests found before the test filter; equal to <paramref name="Total"/> without one.</param>
public sealed record CoverageProgress(string Source, int Done, int Total, int Discovered);

/// <summary>Thrown when a test filter leaves no test to run.</summary>
public sealed class NoTestsSelectedException(int discovered)
    : Exception($"The test filter matches none of the {discovered} tests found.")
{
    /// <summary>How many tests there were to choose from.</summary>
    public int Discovered { get; } = discovered;
}

/// <summary>One test's baseline result and the mutants it reached.</summary>
/// <param name="TestId">The id to run the test by in this run.</param>
/// <param name="DisplayName">The test's full name, stable across runs.</param>
/// <param name="Passed">Whether the test passed with no mutant active.</param>
/// <param name="Duration">The baseline duration.</param>
/// <param name="CoveredMutantIds">The mutants the test reached.</param>
/// <param name="Fingerprint">A hash of the test's source, when known; a cached result is reused only if it is unchanged.</param>
/// <param name="SourceFile">The file that declares the test, when the framework reports it.</param>
/// <param name="HitCounts">
/// How many times the test reached each of <see cref="CoveredMutantIds"/>, in the same order, when the runner counts
/// hits; otherwise null. The hit limit of a mutant run is derived from these.
/// </param>
public sealed record TestCoverage(
    string TestId,
    string DisplayName,
    bool Passed,
    TimeSpan Duration,
    IReadOnlyList<int> CoveredMutantIds,
    string? Fingerprint = null,
    string? SourceFile = null,
    IReadOnlyList<int>? HitCounts = null)
{
    /// <summary>
    /// False when the test passed the first time but failed when run again in the same process. In a warm process it
    /// would fail for any mutant, so the mutants it covers run in a fresh one.
    /// </summary>
    public bool Repeatable { get; init; } = true;

    /// <summary>What the test said when it failed with no mutant active, when the runner knows it.</summary>
    public string? FailureMessage { get; init; }
}

/// <summary>Tests of a mutant that run together, before those of the next stage.</summary>
/// <param name="TestIds">The tests.</param>
/// <param name="Timeout">How long they may take together.</param>
public sealed record TestStage(IReadOnlyList<string> TestIds, TimeSpan Timeout);

/// <summary>The outcome of <see cref="ITestRunner.RunMutantInStagesAsync"/>.</summary>
/// <param name="Result">The verdict, with the time of every stage that ran.</param>
/// <param name="StagesRun">How many stages ran, the one that decided included.</param>
/// <param name="Limit">The time limit of the last one that ran.</param>
public sealed record StagedRunResult(MutantRunResult Result, int StagesRun, TimeSpan Limit);

/// <summary>The outcome of running tests against one mutant.</summary>
/// <param name="Status">The verdict.</param>
/// <param name="KillingTestId">The first failing test, for a kill.</param>
/// <param name="Duration">How long the tests ran.</param>
/// <param name="Reason">Why the runner gave this verdict, when it says more than the status (for example "hit limit reached").</param>
public sealed record MutantRunResult(MutantStatus Status, string? KillingTestId, TimeSpan Duration, string? Reason = null)
{
    /// <summary>The <see cref="Reason"/> of a mutant stopped by its hit limit.</summary>
    public static string HitLimitReason(int hitLimit) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Hit limit reached: the mutant's code ran more than {hitLimit} times (likely an endless loop).");

    /// <summary>The <see cref="Reason"/> of a mutant whose code called itself until the stack was almost full.</summary>
    public const string EndlessRecursionReason = "Hit limit reached: the mutant's code called itself until the stack was almost full (likely endless recursion).";

    /// <summary>The <see cref="Reason"/> of a mutant that made a loop elsewhere in the code endless.</summary>
    public const string EndlessLoopReason = "Hit limit reached: with the mutant, other code ran far more often than without it (likely an endless loop).";

    /// <summary>The reason when a guard in a loop, or in a method that calls itself, counted too much.</summary>
    public const string LoopGuardReason = "Hit limit reached: with the mutant, a loop or a method that calls itself ran far more often than without it (likely endless).";

    /// <summary>The reason when a test process grew far beyond what the tests need without a mutant.</summary>
    public const string MemoryLimitReason = "Hit limit reached: with the mutant, the test process took far more memory than without it (likely an endless loop that collects something).";

    /// <summary>True for a <see cref="HitLimitReason"/>: a stop by hit count, not by the clock.</summary>
    public static bool IsHitLimitReason(string? reason) => reason?.StartsWith("Hit limit reached:", StringComparison.Ordinal) == true;
}
