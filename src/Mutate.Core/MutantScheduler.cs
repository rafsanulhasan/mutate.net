namespace MutateNet.Core;

/// <summary>Settings for <see cref="MutantScheduler"/>.</summary>
public sealed class SchedulerOptions
{
    /// <summary>How many mutants run at once. Match the runner's host count.</summary>
    public int Concurrency { get; init; } = Platform.HalfTheCores(Environment.ProcessorCount);

    /// <summary>
    /// Automatic concurrency: when set above <see cref="Concurrency"/>, and the coverage pass found the hosts kept
    /// well under <see cref="TargetUtilization"/> of the cores busy (<see cref="CoverageResult.HostCpuUtilization"/>),
    /// the mutants run on more hosts at once, up to this many: hosts that wait leave cores idle. Null keeps
    /// <see cref="Concurrency"/> (an explicit <c>--concurrency</c>). The runner's pool must be allowed to grow as far.
    /// </summary>
    public int? MaxConcurrency { get; init; }

    /// <summary>
    /// The share of the cores automatic concurrency aims for, as the coverage pass measures it. The coverage pass runs
    /// every test with coverage on and keeps the hosts busier than the mutant runs that follow (which stop at their
    /// first failure and wait on more round trips), so it aims for every core.
    /// </summary>
    public const double TargetUtilization = 1.0;

    /// <summary>
    /// Automatic concurrency while the mutants run: every <see cref="IdleCheckInterval"/> that leaves cores idle adds
    /// processes, up to <see cref="MaxConcurrency"/>. The coverage pass says nothing about it in the languages that run
    /// it in one process, and too little in .NET, where the mutants' tests may wait more than all tests together.
    /// </summary>
    public bool AddWhenIdle { get; init; }

    /// <summary>With <see cref="AddWhenIdle"/>: from this share of busy cores on, no process is added.</summary>
    public const double IdleThreshold = 0.85;

    /// <summary>How often <see cref="AddWhenIdle"/> looks at the cores.</summary>
    internal TimeSpan IdleCheckInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The busy time of all cores; tests replace it.</summary>
    internal Func<TimeSpan?> BusyTime { get; init; } = MachineLoad.BusyTime;

    /// <summary>Whether memory is too short for another process; tests replace it.</summary>
    internal Func<bool> MemoryIsShort { get; init; } = MachineLoad.MemoryIsShort;

    /// <summary>A mutant's limit is its covering tests' baseline time times this, plus <see cref="TimeoutBase"/>.</summary>
    public double TimeoutFactor { get; init; } = 1.5;

    /// <summary>Added to every mutant's limit, to absorb start-up and scheduling noise.</summary>
    public TimeSpan TimeoutBase { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// <see cref="TimeoutBase"/> in the second look; null for the same. It can be shorter where the first one has room for a busy machine: the
    /// second look measures how long the tests take right now.
    /// </summary>
    public TimeSpan? SecondLookBase { get; init; }

    /// <summary>
    /// A mutant's hit limit is the number of times the coverage pass reached its code times this, and at least
    /// <see cref="HitLimitFloor"/>. Past the limit the run stops and the mutant is a <see cref="MutantStatus.HitLimit"/>
    /// at once (an endless loop), instead of at the time limit. 0 turns the hit limit off. Every language's runner
    /// counts hits.
    /// </summary>
    public double HitLimitFactor { get; init; } = 100;

    /// <summary>Which limits stop a mutant that does not end (<c>--loop-detection</c>).</summary>
    public LoopDetection LoopDetection { get; init; } = LoopDetection.Both;

    /// <summary>
    /// With <see cref="LoopDetection.HitLimit"/>, the time limit of a mutant that has a hit limit, when longer than its
    /// normal one: a deadlock never reaches the hit limit, and without any time limit it would hang the whole run.
    /// </summary>
    public TimeSpan SafetyTimeLimit { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The time limit of a run whose tests take <paramref name="baseline"/> without a mutant. <paramref name="hitLimited"/>
    /// is false for a mutant whose hits cannot be counted: it always gets the normal limit.
    /// </summary>
    internal TimeSpan TimeLimit(TimeSpan baseline, bool hitLimited)
    {
        TimeSpan normal = TimeSpan.FromTicks((long)(baseline.Ticks * TimeoutFactor)) + TimeoutBase;
        return hitLimited && LoopDetection == LoopDetection.HitLimit ? Durations.Max(SafetyTimeLimit, normal) : normal;
    }

    /// <summary>The lowest hit limit, so code the coverage pass reached only a few times still has room to run.</summary>
    public int HitLimitFloor { get; init; } = 1000;

    /// <summary>
    /// A hit limit for the second look at a mutant it stopped: 100 times higher, so that a loop which is only longer can end. A limit that
    /// would pass 10 million that way is only 10 times higher: a loop that fills a list would run out of memory first. 0 stays 0.
    /// </summary>
    public static int RaisedHitLimit(int hitLimit) =>
        (int)Math.Min(int.MaxValue, Math.Min(hitLimit * 100L, Math.Max(10_000_000, hitLimit * 10L)));

    /// <summary>
    /// For a runner that can end a loop without ending its process: how long a mutant that the hit limit stopped may still run in its second
    /// look, once it has run a tenth of its raised hit limit. That is ten times what stopped it at first, or more. The rest of its tests has
    /// room in it too: they may reach the mutant again after a loop that did end.
    /// </summary>
    /// <param name="baseline">How long the tests take without the mutant.</param>
    public static TimeSpan LoopPatience(TimeSpan baseline) => TimeSpan.FromMilliseconds(500) + (1.5 * baseline);

    /// <summary>Earlier verdicts to reuse, and to update with this run's; null runs every mutant.</summary>
    public ResultCache? Cache { get; init; }

    /// <summary>
    /// What the verdicts of all tests depend on, for a runner that cannot tell it for each test: it takes the place of the tests' own
    /// fingerprints. Null leaves those (.NET).
    /// </summary>
    public SharedInputs? Inputs { get; init; }

    /// <summary>
    /// Mutants to test when no cached verdict applies, given the tests that cover them; the rest become
    /// <see cref="MutantStatus.Ignored"/> with <see cref="OutOfScopeReason"/>. Null tests every mutant. Used by <c>--since</c>.
    /// </summary>
    public Func<Mutant, IReadOnlyList<TestCoverage>, bool>? InScope { get; init; }

    /// <summary>The status reason given to mutants <see cref="InScope"/> leaves out.</summary>
    public string OutOfScopeReason { get; init; } = "Out of scope for this run.";

    /// <summary>
    /// The run's completion state: code that stops before every mutant is tested (a budget, for example) marks it
    /// incomplete here, so the CLI exits with its incomplete-run code. Null when nobody needs to know.
    /// </summary>
    public RunCompletion? Completion { get; init; }

    /// <summary>
    /// The most mutants to run tests against (<c>--max-mutants</c>); null runs every one. Only mutants that need a
    /// test run count: reused verdicts, out-of-scope and uncovered mutants are free. The ones tested are spread over
    /// files and mutator groups (<see cref="MutantBudget.Spread"/>); the rest become <see cref="MutantStatus.Ignored"/>
    /// with a reason starting <see cref="MutantBudget.ReasonPrefix"/>, and the run is incomplete.
    /// </summary>
    public int? MaxMutants { get; init; }

    /// <summary>
    /// How long the mutant phase may run (<c>--time-budget</c>), counted from the end of the coverage pass; null has
    /// no limit. Mutants then start in <see cref="MutantBudget.Spread"/> order, none starts once the budget is used,
    /// and those already running finish (each within its own time limit). Mutants that never started are marked like
    /// those outside <see cref="MaxMutants"/>.
    /// </summary>
    public TimeSpan? TimeBudget { get; init; }

    /// <summary>
    /// The most run requests a mutant's covering tests are split into, fastest tests first, each next one only when the
    /// one before killed nothing (<c>--test-stages</c>; see <see cref="TestStages"/>). 1 runs them all in one request.
    /// Only runners that measure their overhead per request (<see cref="CoverageResult.RunOverhead"/>) are split. A
    /// mutant that needs a fresh process keeps the same one for all its stages; the tests that reach other mutants of its file
    /// come first there, with this many stages of their own.
    /// </summary>
    public int MaxTestStages { get; init; } = TestStages.DefaultMaxStages;

    /// <summary>
    /// How long a run that is asked to stop may take to check the verdicts it has. The mutants being tested then are given up
    /// at once: Ctrl+C in a terminal reaches the test processes too, and what they say after it is worth nothing.
    /// </summary>
    public TimeSpan StopGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Saves the verdicts reached so far, every <see cref="CheckpointInterval"/> while mutants are tested, so that a run that is
    /// killed loses little. It gets the cache as it is and the ids of the mutants whose verdict still has to be checked.
    /// Null saves nothing on the way.
    /// </summary>
    public Func<ResultCache, IReadOnlySet<int>, CancellationToken, Task>? Checkpoint { get; init; }

    /// <summary>How often <see cref="Checkpoint"/> is called.</summary>
    public TimeSpan CheckpointInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Where the mutant phase spends its time (requests, verdicts, stages skipped); null records nothing.</summary>
    public RunTimings? Timings { get; init; }

    /// <summary>The clock the time budget and the run's phases are measured on; tests replace it.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// Don't test static mutants (<see cref="Mutant.Static"/>): a reached one becomes <see cref="MutantStatus.Ignored"/>
    /// with <see cref="IgnoredStaticReason"/>, so it leaves the score. <c>--ignore-static</c>.
    /// </summary>
    public bool IgnoreStatic { get; init; }

    /// <summary>The status reason of a static mutant that <see cref="IgnoreStatic"/> leaves out.</summary>
    public const string IgnoredStaticReason = "static mutant (--ignore-static)";

    /// <summary>
    /// Kill confirmation (<c>--confirm-kills</c>): how many times the killing tests run again on the original code
    /// after the mutant phase (see <see cref="KillConfirmation"/>); 0 (default) skips it. A test that fails there is
    /// flaky, and each mutant it killed is tested again without it.
    /// </summary>
    public int ConfirmKills { get; init; }

    /// <summary>
    /// The share of the mutants, in percent, that <see cref="VerdictAudit"/> tests again after the run, with every test in a fresh process
    /// (<c>--audit</c>); 0 (default) for none.
    /// </summary>
    public double AuditPercent { get; init; }

    /// <summary>Picks the mutants of the audit; tests replace it.</summary>
    internal Random Random { get; init; } = Random.Shared;
}

/// <summary>What every test of a run depends on.</summary>
/// <param name="Hash">A hash of it all; null when it cannot be told, so that no verdict is reused.</param>
public sealed record SharedInputs(string? Hash);

/// <summary>Progress after each tested mutant.</summary>
/// <param name="Done">Mutants tested so far.</param>
/// <param name="Total">Mutants that need a test run.</param>
/// <param name="Last">The mutant just finished; null in the first report, made when the mutants start (after the coverage pass).</param>
public sealed record SchedulerProgress(int Done, int Total, Mutant? Last)
{
    /// <summary>How many mutants run at once (in the first report: after automatic concurrency chose).</summary>
    public int Concurrency { get; init; }

    /// <summary>The share of the cores the hosts kept busy in the coverage pass, when measured.</summary>
    public double? HostCpuUtilization { get; init; }

    /// <summary>
    /// Set in the report made when <see cref="SchedulerOptions.AddWhenIdle"/> raised <see cref="Concurrency"/>: the share
    /// of the cores that was busy before.
    /// </summary>
    public double? BusyCores { get; init; }

    /// <summary>Set in the report made when the audit starts (<see cref="SchedulerOptions.AuditPercent"/>).</summary>
    public bool Auditing { get; init; }

    /// <summary>
    /// Set in the reports of the second look (<see cref="SecondLookResult"/>): how many mutants a limit had stopped. The first one has no
    /// <see cref="Last"/>.
    /// </summary>
    public int? SecondLook { get; init; }

    /// <summary>Set in the reports made while the second look goes on: how many of its mutants were tested again so far.</summary>
    public int? LookedAgain { get; init; }

    /// <summary>Set in the report made when survivors are tested once more with pauses (<see cref="Mutant.UsesThreads"/>): how many there are.</summary>
    public int? Pausing { get; init; }

    /// <summary>
    /// Set in the reports while verdicts in doubt are judged again (<see cref="ITestRunner.FindDoubtfulVerdictsAsync"/>): how many there are.
    /// The first one has no <see cref="Last"/>.
    /// </summary>
    public int? InDoubt { get; init; }
}

/// <summary>What a scheduling run did.</summary>
/// <param name="Tests">Tests found by the coverage pass.</param>
/// <param name="CoverageTime">Time spent on the coverage pass.</param>
/// <param name="MutantTime">Time spent running tests against mutants.</param>
/// <param name="Tested">Mutants that had tests run against them.</param>
/// <param name="Reused">Mutants whose verdict came from the result cache.</param>
/// <param name="OutOfScope">Mutants skipped because they were out of scope (for example unchanged since a git ref).</param>
public sealed record SchedulerResult(int Tests, TimeSpan CoverageTime, TimeSpan MutantTime, int Tested, int Reused = 0, int OutOfScope = 0)
{
    /// <summary>Static mutants (<see cref="Mutant.Static"/>) that had tests run against them, each in a fresh process.</summary>
    public int StaticTested { get; init; }

    /// <summary>The summed test time of <see cref="StaticTested"/> (they run in parallel with other mutants).</summary>
    public TimeSpan StaticTime { get; init; }

    /// <summary>Static mutants left untested by <see cref="SchedulerOptions.IgnoreStatic"/>.</summary>
    public int StaticIgnored { get; init; }

    /// <summary>With <see cref="SchedulerOptions.ConfirmKills"/>: kills whose killing test passes on the original code.</summary>
    public int ConfirmedKills { get; init; }

    /// <summary>With <see cref="SchedulerOptions.ConfirmKills"/>: killing tests that failed on the original code too, by name.</summary>
    public IReadOnlyList<string> FlakyTests { get; init; } = [];

    /// <summary>With <see cref="SchedulerOptions.ConfirmKills"/>: mutants killed by a flaky test and tested again without it.</summary>
    public int RetestedKills { get; init; }

    /// <summary>Of <see cref="RetestedKills"/>, how many no other test killed (they now survive).</summary>
    public int UnconfirmedKills { get; init; }

    /// <summary>
    /// With <see cref="SchedulerOptions.ConfirmKills"/>: kills that stand unconfirmed, since their killing test timed
    /// out or crashed on the original code.
    /// </summary>
    public int UncheckedKills { get; init; }

    /// <summary>Time spent confirming kills.</summary>
    public TimeSpan ConfirmTime { get; init; }

    /// <summary>What the second look at the mutants found that a limit had stopped; null when there were none.</summary>
    public SecondLookResult? SecondLook { get; init; }

    /// <summary>With <see cref="SchedulerOptions.AuditPercent"/>: which verdicts were checked, and what was found.</summary>
    public AuditReport? Audit { get; init; }

    /// <summary>Allocations and CPU time of this process during the coverage pass (test hosts not included).</summary>
    public ResourceUse? CoverageUse { get; init; }

    /// <summary>Allocations and CPU time of this process while testing mutants (test hosts not included).</summary>
    public ResourceUse? MutantUse { get; init; }

    /// <summary>Mutants that needed a test run but were left untested because a budget (mutants or time) ran out.</summary>
    public int Untested { get; init; }

    /// <summary>Which budget cut the run short and how much it left, when one did.</summary>
    public string? IncompleteReason { get; init; }

    /// <summary>The runner's fixed cost of one run request, as the coverage pass measured it; zero when not measured.</summary>
    public TimeSpan RunOverhead { get; init; }

    /// <summary>How many mutants ran at once: <see cref="SchedulerOptions.Concurrency"/>, or more by automatic concurrency.</summary>
    public int Concurrency { get; init; }

    /// <summary>The share of the cores the hosts kept busy in the coverage pass, when measured.</summary>
    public double? HostCpuUtilization { get; init; }

    /// <summary>True when the run was asked to stop before it was done.</summary>
    public bool Stopped { get; init; }

    /// <summary>True when a budget or a stop left mutants untested, so the score covers only part of the code.</summary>
    public bool Incomplete => Untested > 0 || Stopped;

    /// <summary>What several runs, one after another, did together; null when none tested anything.</summary>
    public static SchedulerResult? Combine(IReadOnlyList<SchedulerResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return results.Count == 0 ? null : new SchedulerResult(
            results.Sum(r => r.Tests),
            TimeSpan.FromTicks(results.Sum(r => r.CoverageTime.Ticks)),
            TimeSpan.FromTicks(results.Sum(r => r.MutantTime.Ticks)),
            results.Sum(r => r.Tested),
            results.Sum(r => r.Reused),
            results.Sum(r => r.OutOfScope))
        {
            StaticTested = results.Sum(r => r.StaticTested),
            StaticTime = TimeSpan.FromTicks(results.Sum(r => r.StaticTime.Ticks)),
            StaticIgnored = results.Sum(r => r.StaticIgnored),
            ConfirmedKills = results.Sum(r => r.ConfirmedKills),
            FlakyTests = [.. results.SelectMany(r => r.FlakyTests).Distinct(StringComparer.Ordinal)],
            RetestedKills = results.Sum(r => r.RetestedKills),
            UnconfirmedKills = results.Sum(r => r.UnconfirmedKills),
            UncheckedKills = results.Sum(r => r.UncheckedKills),
            ConfirmTime = TimeSpan.FromTicks(results.Sum(r => r.ConfirmTime.Ticks)),
            SecondLook = SecondLookResult.Combine(results.Select(r => r.SecondLook)),
            Audit = AuditReport.Combine(results.Select(r => (r.Audit, 0))),
            Untested = results.Sum(r => r.Untested),
            IncompleteReason = results.Any(r => r.Incomplete) ? string.Join(" ", results.Select(r => r.IncompleteReason).OfType<string>().Distinct(StringComparer.Ordinal)) : null,
            Concurrency = results.Max(r => r.Concurrency),
            Stopped = results.Any(r => r.Stopped),
        };
    }
}

/// <summary>Thrown when tests fail with no mutant active: mutation results would mean nothing.</summary>
public sealed class BaselineFailedException(IReadOnlyList<TestCoverage> failing)
    : Exception("Tests fail without any mutant active: " + string.Join(", ", failing.Take(10).Select(t => t.DisplayName)) + (failing.Count > 10 ? ", ..." : ""))
{
    /// <summary>How many lines of a test's message are shown: enough for an assertion with both values.</summary>
    private const int MaxLines = 12;

    /// <summary>The tests that failed.</summary>
    public IReadOnlyList<string> FailingTests { get; } = [.. failing.Select(t => t.DisplayName)];

    /// <summary>What the first three failing tests said, or null when the runner knows no message.</summary>
    public string? Details { get; } = Describe(failing);

    private static string? Describe(IReadOnlyList<TestCoverage> failing)
    {
        string[] said = [.. failing.Where(t => !string.IsNullOrWhiteSpace(t.FailureMessage)).Take(3).Select(t =>
        {
            string[] lines = t.FailureMessage!.Trim().ReplaceLineEndings("\n").Split('\n');
            IEnumerable<string> shown = lines.Length > MaxLines ? lines.Take(MaxLines).Append("...") : lines;
            return t.DisplayName + ":" + Environment.NewLine + string.Join(Environment.NewLine, shown.Select(l => "    " + l.TrimEnd()));
        })];
        return said.Length == 0 ? null : string.Join(Environment.NewLine, said);
    }
}

/// <summary>
/// Decides which tests run against which mutant and records the outcomes on the mutants. Runs the coverage
/// pass once, marks mutants no test reaches as <see cref="MutantStatus.NoCoverage"/>, then runs each covered
/// mutant's tests (fastest first) through the runner, several mutants at a time.
/// </summary>
public static class MutantScheduler
{
    /// <summary>Ctrl+C reaches every process of a terminal, and a test process can act on it before this one does.</summary>
    private static readonly TimeSpan s_signalDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Tests every <see cref="MutantStatus.Pending"/> mutant in <paramref name="mutants"/>. Cancelled before the first mutant
    /// is tested, it throws; after that it stops (<see cref="SchedulerOptions.StopGrace"/>) and returns what it has, with the
    /// other mutants marked untested (<see cref="SchedulerResult.Stopped"/>).
    /// </summary>
    public static async Task<SchedulerResult> RunAsync(
        IReadOnlyList<Mutant> mutants,
        ITestRunner runner,
        SchedulerOptions options,
        IProgress<SchedulerProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(options);

        await OffContext.Leave();
        long start = options.Clock.GetTimestamp();
        ResourceUse before = ResourceUse.Now();
        CoverageResult coverage = await runner.RunCoveragePassAsync(cancellationToken);
        TimeSpan coverageTime = options.Clock.GetElapsedTime(start);
        ResourceUse coverageUse = ResourceUse.Now() - before;

        if (coverage.Tests.Count == 0 && coverage.Discovered > 0)
        {
            throw new NoTestsSelectedException(coverage.Discovered);
        }

        TestCoverage[] failing = [.. coverage.Tests.Where(t => !t.Passed)];
        if (failing.Length > 0)
        {
            throw new BaselineFailedException(failing);
        }

        coverage = WithInputs(coverage, options);
        Dictionary<string, TestCoverage> tests = coverage.Tests.ToDictionary(t => t.TestId, StringComparer.Ordinal);
        (List<Job> jobs, int reused, int outOfScope, int staticIgnored) = Plan(mutants, coverage, options);
        int needed = jobs.Count;
        int overMax = ApplyMaxMutants(ref jobs, options);
        int outOfTime = 0;
        start = options.Clock.GetTimestamp();
        before = ResourceUse.Now();
        int done = 0;
        var order = new TestOrder(coverage.RunOverhead);
        var killers = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();
        var judgedAt = new System.Collections.Concurrent.ConcurrentDictionary<int, long>();
        var judgedAgain = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();
        // The mutants that a limit stopped: how, until the second look has the last word.
        var stops = new System.Collections.Concurrent.ConcurrentDictionary<int, MutantRunResult>();
        var secondLook = new SecondLook(runner, tests, coverage.RunOverhead, options);
        var looked = new HashSet<int>();
        var pausedLook = new PausedLook(runner);
        TimeSpan lookTime = TimeSpan.Zero;
        int concurrency = AutoConcurrency(options.Concurrency, options.MaxConcurrency, coverage.HostCpuUtilization);
        progress?.Report(new SchedulerProgress(0, jobs.Count, null) { Concurrency = concurrency, HostCpuUtilization = coverage.HostCpuUtilization });
        // Asked to stop, the check of the verdicts there are gets some time.
        using var check = new CancellationTokenSource();
        long stopAsked = 0;
        await using CancellationTokenRegistration stopping = cancellationToken.Register(() =>
        {
            stopAsked = options.Clock.GetTimestamp();
            check.CancelAfter(options.StopGrace);
        });
        using var saved = new CancellationTokenSource();
        Task saving = SaveOnTheWayAsync(saved.Token);
        int stopped = 0;
        int inDoubt = 0;
        string? outOfMemory = null;
        Confirmation confirmation = default;
        AuditReport? audit = null;
        try
        {
            jobs = await WithoutNeedlessTestsAsync(jobs, coverage, runner, cancellationToken);
            await RunJobsAsync(jobs, (job, token) => TestAsync(job, rerun: false, token));
            await LookAgainAsync(jobs);
            IReadOnlyCollection<int> doubtful = await FindDoubtfulAsync();
            // Already counted as done, so the progress stays at the total.
            Job[] again = [.. jobs.Where(j => doubtful.Contains(j.Mutant.Id))];
            inDoubt = again.Length;
            if (inDoubt > 0)
            {
                progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, null) { InDoubt = inDoubt });
            }

            await RunJobsAsync([.. again], (job, token) => TestAsync(job, rerun: true, token));
            await LookAgainAsync(again);
            await PauseAsync();
            if (cancellationToken.IsCancellationRequested || outOfMemory is not null)
            {
                stopped = MarkStopped(again);
            }
            else if (options.ConfirmKills > 0)
            {
                try
                {
                    confirmation = await ConfirmKillsAsync(jobs, killers, runner, secondLook, coverage, tests, options, cancellationToken);
                }
                catch (Exception) when (cancellationToken.IsCancellationRequested)
                {
                    // The verdicts stand, unconfirmed.
                }
            }

            if (options.AuditPercent > 0 && !cancellationToken.IsCancellationRequested && outOfMemory is null)
            {
                progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, null) { Auditing = true });
                Dictionary<int, long>? hits = HitCounts(coverage);
                audit = await VerdictAudit.RunAsync(
                    mutants, runner, tests, m => hits is null ? 0 : HitLimit(hits.GetValueOrDefault(m.Id), options), coverage.RunOverhead, concurrency, options, cancellationToken);
            }
        }
        finally
        {
            await saved.CancelAsync();
            await saving;
        }

        bool wasStopped = cancellationToken.IsCancellationRequested || outOfMemory is not null;
        Job[] statics = [.. jobs.Where(j => j.Mutant.Static && j.Mutant.Status != MutantStatus.Ignored)];
        return new SchedulerResult(coverage.Tests.Count, coverageTime, options.Clock.GetElapsedTime(start), jobs.Count - outOfTime - stopped, reused, outOfScope)
        {
            StaticTested = statics.Length,
            StaticTime = TimeSpan.FromMilliseconds(statics.Sum(j => j.Mutant.TestMilliseconds ?? 0)),
            StaticIgnored = staticIgnored,
            ConfirmedKills = confirmation.Confirmed,
            FlakyTests = confirmation.FlakyTests ?? [],
            RetestedKills = confirmation.Retested,
            UnconfirmedKills = confirmation.Unconfirmed,
            UncheckedKills = confirmation.Unchecked,
            ConfirmTime = confirmation.Time,
            SecondLook = looked.Count == 0 ? null : CountLooks(),
            Audit = audit,
            CoverageUse = coverageUse,
            MutantUse = ResourceUse.Now() - before,
            Untested = overMax + outOfTime + stopped,
            Stopped = wasStopped,
            RunOverhead = coverage.RunOverhead,
            Concurrency = concurrency,
            HostCpuUtilization = coverage.HostCpuUtilization,
            IncompleteReason = IncompleteReason(options, needed, overMax, outOfTime, wasStopped ? stopped : null, outOfMemory),
        };

        async Task RunJobsAsync(List<Job> batch, Func<Job, CancellationToken, ValueTask> test)
        {
            if (outOfMemory is not null)
            {
                return;
            }

            int most = options.AddWhenIdle ? Math.Max(concurrency, options.MaxConcurrency ?? 0) : concurrency;
            using var free = new SemaphoreSlim(concurrency);
            using var finished = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            int left = batch.Count;
            Task adding = AddWhenIdleAsync(free, () => Volatile.Read(ref left), most, finished.Token);
            try
            {
                await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = most, CancellationToken = cancellationToken }, async (job, token) =>
                {
                    await free.WaitAsync(token);
                    try
                    {
                        await test(job, token);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref left);
                        free.Release();
                    }
                });
            }
            catch (NotEnoughMemoryException ex)
            {
                outOfMemory = ex.Message;
            }
            catch (Exception)
            {
                // Ctrl+C can end a test process a moment before this one hears of it.
                await Task.Delay(s_signalDelay, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (!cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
            finally
            {
                await finished.CancelAsync();
                await adding;
            }
        }

        SecondLookResult CountLooks()
        {
            ILookup<MutantStatus, Job> ends = jobs.Where(j => looked.Contains(j.Mutant.Id)).ToLookup(j => j.Mutant.Status);
            return new SecondLookResult(
                looked.Count,
                ends[MutantStatus.Timeout].Count() + ends[MutantStatus.HitLimit].Count(),
                ends[MutantStatus.Killed].Count(),
                ends[MutantStatus.Survived].Count(),
                ends[MutantStatus.Unconfirmed].Count(),
                lookTime);
        }

        // Every stopped mutant of the batch gets its second look. Until then it is unconfirmed, and stays so when the run ends before.
        async Task LookAgainAsync(IReadOnlyCollection<Job> batch)
        {
            // The slowest first: a loop that has to wait for the clock would otherwise go on alone at the end.
            List<Job> stopped = [.. batch.Where(j => stops.ContainsKey(j.Mutant.Id)).OrderByDescending(j => stops[j.Mutant.Id].Duration)];
            if (stopped.Count == 0 || cancellationToken.IsCancellationRequested || outOfMemory is not null)
            {
                return;
            }

            long began = options.Clock.GetTimestamp();
            looked.UnionWith(stopped.Select(j => j.Mutant.Id));
            progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, null) { SecondLook = stopped.Count, Concurrency = concurrency });

            // Beside the looks, once: which of these tests fail or hang on the original code. They prove nothing about a mutant.
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task<KillCheck> checking = OutOfTime(out _) ? Task.FromResult(new KillCheck(new HashSet<string>(), new HashSet<string>())) : KillConfirmation.CheckAsync(
                runner, [.. stopped.SelectMany(j => j.TestIds).Distinct(StringComparer.Ordinal)], ids => secondLook.TimeLimit(ids, hitLimited: false), runs: 1, over.Token);
            var results = new System.Collections.Concurrent.ConcurrentDictionary<int, MutantRunResult>();
            int again = 0;
            try
            {
                await RunJobsAsync(stopped, async (job, token) =>
                {
                    if (OutOfTime(out TimeSpan budget))
                    {
                        results[job.Mutant.Id] = SecondLook.Unconfirmed(stops[job.Mutant.Id], $"The --time-budget of {MutantBudget.FormatDuration(budget)} ran out before a second look.");
                        return;
                    }

                    results[job.Mutant.Id] = await secondLook.LookAsync(job.Mutant, job.Requests(_ => true), job.HitLimit, job.FreshHost, stops[job.Mutant.Id], token);
                    progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, null) { SecondLook = stopped.Count, LookedAgain = Interlocked.Increment(ref again) });
                });
            }
            catch
            {
                await over.CancelAsync();
                await ((Task)checking).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                throw;
            }

            HashSet<string> bad = [];
            if (cancellationToken.IsCancellationRequested || outOfMemory is not null)
            {
                await over.CancelAsync();
                await ((Task)checking).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                return;
            }

            try
            {
                KillCheck check = await checking;
                bad = [.. check.Failing, .. check.Unfinished];
            }
            catch (NotEnoughMemoryException ex)
            {
                outOfMemory = ex.Message;
                return;
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await RunJobsAsync(stopped, async (job, token) =>
            {
                MutantRunResult first = stops[job.Mutant.Id];
                MutantRunResult result = results[job.Mutant.Id];
                bool proven = result.Status == MutantStatus.Survived || (result.Status == MutantStatus.Killed && (result.KillingTestId is not { } killer || !bad.Contains(killer)));
                if (!proven && job.TestIds.Any(bad.Contains) && !OutOfTime(out _))
                {
                    string[] others = [.. job.TestIds.Where(t => !bad.Contains(t))];
                    if (others.Length > 0)
                    {
                        result = await secondLook.LookAsync(job.Mutant, job.Requests(t => !bad.Contains(t)), job.HitLimit, job.FreshHost, first, token);
                    }

                    if (others.Length == 0 || result.Status == MutantStatus.Survived)
                    {
                        result = SecondLook.Unconfirmed(first, $"{NameOf(job.TestIds.First(bad.Contains), tests)} fails or does not end without the mutant either, and no other test finds it.");
                    }
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                stops.TryRemove(job.Mutant.Id, out _);
                Settled(job, result, result.Reason);
                progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, job.Mutant) { SecondLook = stopped.Count });
            });
            TimeSpan took = options.Clock.GetElapsedTime(began);
            lookTime += took;
            options.Timings?.Add("second look", took, stopped.Count);
        }

        bool OutOfTime(out TimeSpan budget)
        {
            budget = options.TimeBudget ?? TimeSpan.MaxValue;
            return options.TimeBudget is not null && options.Clock.GetElapsedTime(start) >= budget;
        }

        // Keeps a verdict: on the mutant, in the cache, and for the order of the tests to come.
        void Settled(Job job, MutantRunResult result, string? reason)
        {
            if (result.Status == MutantStatus.Killed && result.KillingTestId is { } killerId)
            {
                killers[job.Mutant.Id] = killerId;
                order.Killed(job.Mutant.FilePath, killerId, result.Duration);
            }
            else
            {
                killers.TryRemove(job.Mutant.Id, out _);
            }

            job.Mutant.TestMilliseconds = result.Duration.TotalMilliseconds;
            Settle(job.Mutant, result.Status, reason, NameOf(result.KillingTestId, tests));
            if (pausedLook.Needs(job.Mutant))
            {
                // It may have been lucky: no verdict to reuse before it had its look with pauses.
                options.Cache?.Forget(job.Mutant);
                return;
            }

            options.Cache?.Record(job.Mutant, job.DependsOn);
        }

        // The survivors in code where threads meet, once more. One that the run has no time left for stays a survivor, but is not saved.
        async Task PauseAsync()
        {
            Job[] survivors = [.. jobs.Where(j => pausedLook.Needs(j.Mutant))];
            if (survivors.Length == 0 || cancellationToken.IsCancellationRequested || outOfMemory is not null || OutOfTime(out _))
            {
                return;
            }

            long began = options.Clock.GetTimestamp();
            progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, null) { Pausing = survivors.Length });
            await RunJobsAsync([.. survivors], async (job, token) =>
            {
                if (OutOfTime(out _))
                {
                    return;
                }

                MutantRunResult result = await pausedLook.LookAsync(job.Mutant.Id, job.TestIds, secondLook.TimeLimit(job.TestIds, job.HitLimit > 0), job.HitLimit, token);
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                job.Mutant.TestMilliseconds += result.Duration.TotalMilliseconds;
                if (result.KillingTestId is { } killerId)
                {
                    killers[job.Mutant.Id] = killerId;
                    Settle(job.Mutant, result.Status, result.Reason, NameOf(killerId, tests));
                    progress?.Report(new SchedulerProgress(jobs.Count, jobs.Count, job.Mutant) { Pausing = survivors.Length });
                }

                options.Cache?.Record(job.Mutant, job.DependsOn);
            });
            options.Timings?.Add("paused look", options.Clock.GetElapsedTime(began), survivors.Length);
        }

        async Task<IReadOnlyCollection<int>> FindDoubtfulAsync()
        {
            try
            {
                return await runner.FindDoubtfulVerdictsAsync(check.Token);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                return runner.UncheckedVerdicts;
            }
        }

        // Every mutant that has no verdict, or one in doubt that was not reached again.
        int MarkStopped(Job[] doubtful)
        {
            int marked = 0;
            foreach (Job job in jobs)
            {
                bool inDoubt = (doubtful.Contains(job) && !judgedAgain.ContainsKey(job.Mutant.Id))
                    || (stopAsked != 0 && judgedAt.TryGetValue(job.Mutant.Id, out long at) && options.Clock.GetElapsedTime(at, stopAsked) < s_signalDelay);
                if (job.Mutant.Status != MutantStatus.Pending && !inDoubt)
                {
                    continue;
                }

                Settle(job.Mutant, MutantStatus.Ignored, StoppedReason);
                job.Mutant.TestMilliseconds = null;
                if (inDoubt)
                {
                    options.Cache?.Record(job.Mutant, job.DependsOn);
                }

                marked++;
            }

            return marked;
        }

        async Task SaveOnTheWayAsync(CancellationToken token)
        {
            if (options.Checkpoint is not { } save || options.Cache is not { } cache)
            {
                return;
            }

            using var timer = new PeriodicTimer(options.CheckpointInterval, options.Clock);
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    // In this order: a verdict that comes in between is not in the copy.
                    ResultCache copy = cache.Copy();
                    await save(copy, runner.UncheckedVerdicts.ToHashSet(), token);
                }
            }
            catch (OperationCanceledException)
            {
                // The mutants are done.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The save at the end says what is wrong with the file.
            }
        }

        async Task AddWhenIdleAsync(SemaphoreSlim free, Func<int> left, int most, CancellationToken token)
        {
            while (concurrency < most)
            {
                var meter = new CoreMeter(options.BusyTime, Environment.ProcessorCount, options.Clock);
                await Task.Delay(options.IdleCheckInterval, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                // More processes than mutants left would only cost their start.
                double? busy = meter.Read();
                int wanted = Math.Min(WhenIdle(concurrency, most, busy), left());
                if (wanted > concurrency && !options.MemoryIsShort())
                {
                    int added = wanted - concurrency;
                    concurrency = wanted;
                    progress?.Report(new SchedulerProgress(Volatile.Read(ref done), jobs.Count, null) { Concurrency = wanted, BusyCores = busy });
                    free.Release(added);
                }
            }
        }

        async ValueTask TestAsync(Job job, bool rerun, CancellationToken token)
        {
            if (OutOfTime(out TimeSpan budget))
            {
                Settle(job.Mutant, MutantStatus.Ignored, $"{MutantBudget.ReasonPrefix} the --time-budget of {MutantBudget.FormatDuration(budget)} ran out before it started.");
                if (rerun)
                {
                    // The verdict in doubt must not be reused either.
                    options.Cache?.Record(job.Mutant, job.DependsOn);
                }

                Interlocked.Increment(ref outOfTime);
                return;
            }

            Job arranged = order.Arrange(job, rerun ? killers.GetValueOrDefault(job.Mutant.Id) : null);
            (MutantRunResult result, TimeSpan limit) = await RunJobAsync(arranged, runner, coverage.RunOverhead, options, token);
            if (cancellationToken.IsCancellationRequested)
            {
                // What stopped the run may have stopped the tests too.
                return;
            }

            judgedAt[job.Mutant.Id] = options.Clock.GetTimestamp();

            if (rerun)
            {
                judgedAgain[job.Mutant.Id] = true;
            }

            string? reason = ReasonFor(result, limit);
            if (SecondLook.IsStop(result.Status))
            {
                stops[job.Mutant.Id] = result with { Reason = reason };
                result = SecondLook.Unconfirmed(result with { Reason = reason }, "The run ended before a second look.");
                reason = result.Reason;
            }
            else
            {
                stops.TryRemove(job.Mutant.Id, out _);
            }

            Settled(job, result, reason);
            progress?.Report(rerun
                ? new SchedulerProgress(jobs.Count, jobs.Count, job.Mutant) { InDoubt = inDoubt }
                : new SchedulerProgress(Interlocked.Increment(ref done), jobs.Count, job.Mutant));
        }
    }

    private static string? ReasonFor(MutantRunResult result, TimeSpan limit) => result.Status switch
    {
        MutantStatus.Timeout => result.Reason ?? $"Did not finish within {limit.TotalMilliseconds:0} ms.",
        MutantStatus.HitLimit => result.Reason,
        MutantStatus.RuntimeError => result.Reason ?? "The test host failed without reporting a test result.",
        _ => null,
    };

    /// <summary>The status reason of the mutants that a stopped run did not test.</summary>
    internal const string StoppedReason = MutantBudget.ReasonPrefix + " the run was stopped before.";

    /// <summary>
    /// How many mutants to run at once after a while in which <paramref name="busy"/> of the cores were busy: as many as
    /// would fill them, at most twice as many as before, so that the next look can correct a wrong guess.
    /// </summary>
    internal static int WhenIdle(int current, int max, double? busy)
    {
        if (busy is not { } used || used >= SchedulerOptions.IdleThreshold)
        {
            return current;
        }

        return Math.Max(current, Math.Min(max, (int)Math.Ceiling(Math.Min(2.0 * current, current / Math.Max(used, 0.01)))));
    }

    /// <summary>
    /// How many mutants to run at once: <paramref name="current"/>, raised toward <paramref name="max"/> when the hosts
    /// kept only <paramref name="utilization"/> of the cores busy, in proportion to what
    /// <see cref="SchedulerOptions.TargetUtilization"/> would take.
    /// </summary>
    internal static int AutoConcurrency(int current, int? max, double? utilization)
    {
        // A measurement of 0 says nothing.
        return utilization > 0
            ? (int)Math.Clamp(Math.Ceiling(current * SchedulerOptions.TargetUtilization / utilization.Value), current, Math.Max(current, max ?? current))
            : current;
    }

    /// <summary>
    /// Runs a job's tests against its mutant, stage by stage (<see cref="Job.Stages"/>): the next stage only when every
    /// test so far passed. Returns the verdict, with the time of every stage that ran, and the time limit of the last.
    /// </summary>
    internal static async Task<(MutantRunResult Result, TimeSpan Limit)> RunJobAsync(Job job, ITestRunner runner, TimeSpan overhead, SchedulerOptions options, CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        TimeSpan total = TimeSpan.Zero;
        MutantRunResult? result = null;
        TimeSpan limit = TimeSpan.Zero;
        int start = 0;
        int ran = 0;
        TestStage[] stages = [.. job.Stages.Select((end, i) =>
        {
            int from = i == 0 ? 0 : job.Stages[i - 1];
            return new TestStage([.. job.TestIds.Skip(from).Take(end - from)], options.TimeLimit(Baseline(job, from, end) + overhead, job.HitLimit > 0));
        })];
        if (job.FreshHost && stages.Length > 1)
        {
            long requestStart = options.Clock.GetTimestamp();
            (result, ran, limit) = await runner.RunMutantInStagesAsync(job.Mutant.Id, stages, job.HitLimit, cancellationToken);
            options.Timings?.Add("mutant run", options.Clock.GetElapsedTime(requestStart));
            total = result.Duration;
            start = job.Stages[ran - 1];
        }
        else
        {
            foreach (TestStage stage in stages)
            {
                limit = stage.Timeout;
                long requestStart = options.Clock.GetTimestamp();
                result = await runner.RunMutantAsync(job.Mutant.Id, stage.TestIds, limit, job.FreshHost, job.HitLimit, cancellationToken);
                options.Timings?.Add("mutant run", options.Clock.GetElapsedTime(requestStart));
                total += result.Duration;
                start = job.Stages[ran];
                ran++;
                if (result.Status != MutantStatus.Survived)
                {
                    break;
                }
            }
        }

        if (options.Timings is { } timings)
        {
            timings.Add("mutant " + ReportFormats.Label(result!.Status).ToLowerInvariant(), total);
            if (job.Stages.Count > 1)
            {
                timings.Add("staged mutant", total);
                if (ran < job.Stages.Count)
                {
                    // The tests of the stages left out, at their baseline time: what the early stop saved.
                    timings.Add("stages skipped", Baseline(job, start, job.TestIds.Count), job.Stages.Count - ran);
                }
            }
        }

        return (result! with { Duration = total }, limit);
    }

    /// <summary>The baseline time of the job's tests from one index up to another.</summary>
    private static TimeSpan Baseline(Job job, int from, int to) => Sum(job.Covering.Skip(from).Take(to - from));

    private static TimeSpan Sum(IEnumerable<TestCoverage> tests) => tests.Aggregate(TimeSpan.Zero, (sum, t) => sum + t.Duration);

    /// <summary>The full name of a test, or its id when the coverage pass did not see it.</summary>
    private static string? NameOf(string? testId, Dictionary<string, TestCoverage> tests) =>
        testId is null ? null : tests.GetValueOrDefault(testId)?.DisplayName ?? testId;

    private static void Settle(Mutant mutant, MutantStatus status, string? reason, string? killingTest = null)
    {
        mutant.Status = status;
        mutant.KillingTest = killingTest;
        mutant.StatusReason = reason;
    }

    private readonly record struct Confirmation(int Confirmed, IReadOnlyList<string>? FlakyTests, int Retested, int Unconfirmed, int Unchecked, TimeSpan Time);

    /// <summary>
    /// Runs every killing test again on the original code (<see cref="KillConfirmation"/>), then tests each mutant a
    /// flaky test killed again with its other covering tests.
    /// </summary>
    private static async Task<Confirmation> ConfirmKillsAsync(
        List<Job> jobs, System.Collections.Concurrent.ConcurrentDictionary<int, string> killers, ITestRunner runner, SecondLook secondLook, CoverageResult coverage, Dictionary<string, TestCoverage> tests, SchedulerOptions options, CancellationToken cancellationToken)
    {
        long started = options.Clock.GetTimestamp();
        Job[] killed = [.. jobs.Where(j => killers.ContainsKey(j.Mutant.Id))];
        TimeSpan TimeLimit(IEnumerable<string> ids, bool hitLimited) =>
            options.TimeLimit(Sum(ids.Select(tests.GetValueOrDefault).OfType<TestCoverage>()) + coverage.RunOverhead, hitLimited);

        var flaky = new HashSet<string>(StringComparer.Ordinal);
        var unfinished = new HashSet<string>(StringComparer.Ordinal);
        var passed = new HashSet<string>(StringComparer.Ordinal);
        int confirmed = 0;
        int retested = 0;
        int unconfirmed = 0;
        int uncheckedKills = 0;
        // The flaky test that killed the mutant first, once it was tested again.
        List<(Job Job, string Killer, string? First)> kills = [.. killed.Select(j => (j, killers[j.Mutant.Id], (string?)null))];
        while (kills.Count > 0)
        {
            // A test that killed only after a flaky one was left out gets the same check, or its kill would prove as little.
            string[] unknown = [.. kills.Select(k => k.Killer).Distinct(StringComparer.Ordinal).Where(t => !passed.Contains(t) && !flaky.Contains(t) && !unfinished.Contains(t))];
            if (unknown.Length > 0)
            {
                KillCheck check = await KillConfirmation.CheckAsync(runner, unknown, ids => TimeLimit(ids, hitLimited: false), options.ConfirmKills, cancellationToken);
                flaky.UnionWith(check.Failing);
                unfinished.UnionWith(check.Unfinished);
                passed.UnionWith(unknown.Where(t => !check.Failing.Contains(t) && !check.Unfinished.Contains(t)));
            }

            var again = new List<(Job, string, string?)>();
            foreach ((Job job, string killer, string? first) in kills)
            {
                if (passed.Contains(killer))
                {
                    job.Mutant.KillConfirmed = true;
                    confirmed += first is null ? 1 : 0;
                    continue;
                }

                if (!flaky.Contains(killer))
                {
                    // The kill stands, but nothing shows that the test passes without the mutant.
                    uncheckedKills += first is null ? 1 : 0;
                    continue;
                }

                retested += first is null ? 1 : 0;
                string? flakyName = first ?? NameOf(killer, tests);
                string[] others = [.. job.TestIds.Where(t => !flaky.Contains(t))];
                if (others.Length == 0)
                {
                    Settle(job.Mutant, MutantStatus.Survived, job.TestIds.Count(flaky.Contains) == 1
                        ? $"Killed only by {flakyName}, which also fails without the mutant; no other test covers it."
                        : $"Killed only by tests that also fail without the mutant, such as {flakyName}.");
                    unconfirmed++;
                    options.Cache?.Record(job.Mutant, job.DependsOn);
                    continue;
                }

                TimeSpan limit = TimeLimit(others, job.HitLimit > 0);
                MutantRunResult result = await runner.RunMutantAsync(job.Mutant.Id, others, limit, job.FreshHost, job.HitLimit, cancellationToken);
                if (SecondLook.IsStop(result.Status))
                {
                    result = await secondLook.LookAsync(job.Mutant, job.Requests(t => !flaky.Contains(t)), job.HitLimit, job.FreshHost, result with { Reason = ReasonFor(result, limit) }, cancellationToken);
                }

                Settle(job.Mutant, result.Status, result.Status == MutantStatus.Killed ? null : $"{(result.Reason is { } why ? why.Trim() + " " : "")}Killed first by {flakyName}, which also fails without the mutant; tested again without it.", NameOf(result.KillingTestId, tests));
                if (result.Status != MutantStatus.Killed)
                {
                    unconfirmed += SecondLook.IsStop(result.Status) ? 0 : 1;
                }
                else if (result.KillingTestId is { } other && others.Contains(other))
                {
                    again.Add((job, other, flakyName));
                }

                options.Cache?.Record(job.Mutant, job.DependsOn);
            }

            kills = again;
        }

        string[] flakyNames = [.. flaky.Select(t => NameOf(t, tests)!).Order(StringComparer.Ordinal)];
        return new Confirmation(confirmed, flakyNames, retested, unconfirmed, uncheckedKills, options.Clock.GetElapsedTime(started));
    }

    /// <summary>
    /// Keeps the first <see cref="SchedulerOptions.MaxMutants"/> jobs in <see cref="MutantBudget.Spread"/> order and
    /// marks the rest untested; returns how many it dropped. With a time budget the jobs stay in that order, so the
    /// ones the budget reaches are spread too; otherwise the longest still go first.
    /// </summary>
    internal static int ApplyMaxMutants(ref List<Job> jobs, SchedulerOptions options)
    {
        if (options.MaxMutants is not { } max || jobs.Count <= max)
        {
            if (options.TimeBudget is not null)
            {
                jobs = MutantBudget.Spread(jobs, j => j.Mutant);
            }

            return 0;
        }

        List<Job> spread = MutantBudget.Spread(jobs, j => j.Mutant);
        foreach (Job job in spread.Skip(max))
        {
            Settle(job.Mutant, MutantStatus.Ignored, $"{MutantBudget.ReasonPrefix} outside the --max-mutants budget of {max}.");
        }

        int dropped = spread.Count - Math.Max(0, max);
        jobs = spread.Take(max).ToList();
        if (options.TimeBudget is null)
        {
            jobs = LongestFirst(jobs);
        }

        return dropped;
    }

    /// <summary>
    /// The jobs of mutants that get every test because their code runs once per process, with only the tests that the runner knows to reach
    /// them in a new process.
    /// </summary>
    private static async Task<List<Job>> WithoutNeedlessTestsAsync(List<Job> jobs, CoverageResult coverage, ITestRunner runner, CancellationToken cancellationToken)
    {
        var atLoad = coverage.StaticMutantIds.ToHashSet();
        int[] ids = [.. jobs.Where(j => j.FreshHost && j.Covering.Count == coverage.Tests.Count && !atLoad.Contains(j.Mutant.Id)).Select(j => j.Mutant.Id)];
        if (ids.Length == 0)
        {
            return jobs;
        }

        try
        {
            IReadOnlyDictionary<int, IReadOnlySet<string>> needed = await runner.FindTestsInNewProcessAsync(ids, cancellationToken);
            return needed.Count == 0 ? jobs : LongestFirst(jobs.Select(j => needed.TryGetValue(j.Mutant.Id, out IReadOnlySet<string>? tests) ? j.Only(tests) : j));
        }
        catch (Exception ex) when (ex is NotEnoughMemoryException || cancellationToken.IsCancellationRequested)
        {
            // The first mutant ends the run in order.
            return jobs;
        }
    }

    private static List<Job> LongestFirst(IEnumerable<Job> jobs) => [.. jobs.OrderByDescending(j => j.BaselineTime)];

    private static string? IncompleteReason(SchedulerOptions options, int needed, int overMax, int outOfTime, int? stopped, string? outOfMemory)
    {
        if (overMax + outOfTime == 0 && stopped is null)
        {
            return null;
        }

        string? max = overMax > 0 ? $"--max-mutants {options.MaxMutants} left {overMax} untested" : null;
        string? time = outOfTime > 0 ? $"--time-budget {MutantBudget.FormatDuration(options.TimeBudget!.Value)} ran out with {outOfTime} not started" : null;
        string? stop = stopped is { } left ? $"stopped with {left} not tested" : null;
        string memory = outOfMemory is null ? "" : outOfMemory + " ";
        return $"{memory}{string.Join("; ", new[] { max, time, stop }.OfType<string>())} ({overMax + outOfTime + (stopped ?? 0)} of {needed} mutants that needed a test run).";
    }

    /// <summary>The tests with fingerprints that also cover what the run's options change about a verdict.</summary>
    internal static CoverageResult WithInputs(CoverageResult coverage, SchedulerOptions options)
    {
        var usual = new SchedulerOptions();
        string limits = (options.HitLimitFactor, options.HitLimitFloor, options.LoopDetection) == (usual.HitLimitFactor, usual.HitLimitFloor, usual.LoopDetection)
            ? ""
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"|limit={options.HitLimitFactor},{options.HitLimitFloor},{options.LoopDetection}");
        if ((options.TimeoutFactor, options.TimeoutBase) != (usual.TimeoutFactor, usual.TimeoutBase))
        {
            limits += string.Create(System.Globalization.CultureInfo.InvariantCulture, $"|time={options.TimeoutFactor},{options.TimeoutBase.TotalMilliseconds}");
        }

        return options.Inputs is null && limits.Length == 0
            ? coverage
            : coverage with { Tests = [.. coverage.Tests.Select(t => t with { Fingerprint = (options.Inputs is { } inputs ? inputs.Hash : t.Fingerprint) is { } own ? own + limits : null })] };
    }

    /// <summary>
    /// Pairs each pending mutant with the tests that reach it, fastest first, and marks the rest
    /// <see cref="MutantStatus.NoCoverage"/>. Mutants reached outside any test get every test. Longest jobs go
    /// first so a slow mutant does not finish the run alone. A mutant that runs once per process, or in code that
    /// fills state the process keeps, and was reached at all gets every test, in a fresh host. A mutant the coverage pass reached only
    /// outside any test is static too (<see cref="Mutant.Static"/>); with <see cref="SchedulerOptions.IgnoreStatic"/> reached
    /// static mutants are ignored.
    /// </summary>
    internal static (List<Job> Jobs, int Reused, int OutOfScope, int StaticIgnored) Plan(IReadOnlyList<Mutant> mutants, CoverageResult coverage, SchedulerOptions options)
    {
        int reused = 0;
        int outOfScope = 0;
        int staticIgnored = 0;
        var byMutant = new Dictionary<int, List<TestCoverage>>();
        foreach (TestCoverage test in coverage.Tests)
        {
            foreach (int id in test.CoveredMutantIds)
            {
                if (!byMutant.TryGetValue(id, out List<TestCoverage>? list))
                {
                    list = [];
                    byMutant.Add(id, list);
                }

                list.Add(test);
            }
        }

        var staticIds = new HashSet<int>(coverage.StaticMutantIds);
        var processStateIds = new HashSet<int>(coverage.ProcessStateMutantIds);
        Dictionary<int, long>? hitCounts = HitCounts(coverage);
        Func<string, IReadOnlySet<string>> testsNear = TestOrder.TestsNear(
            mutants, byMutant, coverage.Tests.Count, m => m.RunsOncePerProcess || staticIds.Contains(m.Id) || processStateIds.Contains(m.Id));
        var jobs = new List<Job>();
        foreach (Mutant mutant in mutants)
        {
            if (mutant.Status != MutantStatus.Pending)
            {
                continue;
            }

            bool atLoad = staticIds.Contains(mutant.Id);
            bool reached = atLoad || byMutant.ContainsKey(mutant.Id);
            if (atLoad && !byMutant.ContainsKey(mutant.Id))
            {
                // Reached while the process started or loaded the code, and by no test: a static mutant.
                mutant.Static = true;
            }

            bool oncePerProcess = mutant.Static || processStateIds.Contains(mutant.Id);
            // Code that runs once per process ran during whichever test touched its type first, so per-test
            // coverage says little about it: in a fresh process any test that touches the type runs it again.
            // Unless the coverage pass recorded who depends on it, and that did not change from one run to the next.
            bool known = mutant.CoveredByReads && !processStateIds.Contains(mutant.Id);
            IReadOnlyList<TestCoverage> tests = atLoad || (reached && oncePerProcess && !known)
                ? coverage.Tests
                : byMutant.TryGetValue(mutant.Id, out List<TestCoverage>? covering) ? covering : [];
            mutant.CoveringTests = tests.Count;
            if (tests.Count == 0 && options.InScope is { } scope && !scope(mutant, tests))
            {
                Settle(mutant, MutantStatus.Ignored, options.OutOfScopeReason);
                outOfScope++;
                continue;
            }

            if (tests.Count == 0)
            {
                Settle(mutant, MutantStatus.NoCoverage, "No test reaches this code.");
                continue;
            }

            if (options.IgnoreStatic && mutant.Static)
            {
                Settle(mutant, MutantStatus.Ignored, SchedulerOptions.IgnoredStaticReason);
                staticIgnored++;
                continue;
            }

            if (options.Cache is { } cache && cache.TryReuse(mutant, tests, out MutantStatus status, out string? killingTest, out string? reason)
                && (status != MutantStatus.HitLimit || HitLimit(0, options) > 0)
                // Up to preview7 it was tested in a warm host, where it could survive by chance.
                && !(status == MutantStatus.Survived && mutant.NeedsFreshHost))
            {
                Settle(mutant, status, reason, killingTest);
                mutant.Reused = true;
                reused++;
                continue;
            }

            if (options.InScope is { } inScope && !inScope(mutant, tests))
            {
                Settle(mutant, MutantStatus.Ignored, options.OutOfScopeReason);
                outOfScope++;
                continue;
            }

            TestCoverage[] ordered = [.. tests.OrderBy(t => t.Duration).ThenBy(t => t.TestId, StringComparer.Ordinal)];
            int hitLimit = hitCounts is null ? 0 : HitLimit(hitCounts.GetValueOrDefault(mutant.Id), options);
            // Code reached at load time (static, or also by tests) only runs again with the mutant active in a new process.
            bool freshHost = oncePerProcess || atLoad || mutant.NeedsFreshHost || tests.Any(t => !t.Repeatable);
            IReadOnlyList<int> stages = Split(ordered);
            if (freshHost && stages.Count > 1)
            {
                // Which test ran the mutant's code first is chance, so its own coverage names no likely killer. The rest of its file does.
                IReadOnlySet<string> near = testsNear(mutant.FilePath);
                TestCoverage[] close = [.. ordered.Where(t => near.Contains(t.TestId))];
                if (close.Length > 0 && close.Length < ordered.Length)
                {
                    TestCoverage[] far = [.. ordered.Where(t => !near.Contains(t.TestId))];
                    ordered = [.. close, .. far];
                    stages = [.. Split(close), .. Split(far).Select(end => end + close.Length)];
                }
            }

            jobs.Add(new Job(mutant, [.. ordered.Select(t => t.TestId)], Sum(ordered), ordered, stages, hitLimit, freshHost));
        }

        return (LongestFirst(jobs), reused, outOfScope, staticIgnored);

        IReadOnlyList<int> Split(TestCoverage[] tests) => TestStages.Split([.. tests.Select(t => t.Duration)], coverage.RunOverhead, options.MaxTestStages);
    }

    /// <summary>The hit limit for a mutant the coverage pass reached <paramref name="hits"/> times; 0 when the limit is off.</summary>
    internal static int HitLimit(long hits, SchedulerOptions options)
    {
        if (options.HitLimitFactor <= 0 || options.LoopDetection == LoopDetection.Timeout)
        {
            return 0;
        }

        double limit = Math.Max(options.HitLimitFloor, hits * options.HitLimitFactor);
        return (int)Math.Clamp(limit, 1, int.MaxValue);
    }

    /// <summary>
    /// How many times the coverage pass reached each mutant, over every test and outside them, or null when the
    /// runner does not count hits. A run is limited by the total: its tests are those that reach the mutant (or all).
    /// </summary>
    private static Dictionary<int, long>? HitCounts(CoverageResult coverage)
    {
        bool counted = coverage.StaticHitCounts is not null;
        var totals = new Dictionary<int, long>();
        foreach (TestCoverage test in coverage.Tests)
        {
            if (test.HitCounts is { } counts)
            {
                counted = true;
                Add(totals, test.CoveredMutantIds, counts);
            }
        }

        if (coverage.StaticHitCounts is { } staticCounts)
        {
            Add(totals, coverage.StaticMutantIds, staticCounts);
        }

        return counted ? totals : null;

        static void Add(Dictionary<int, long> totals, IReadOnlyList<int> ids, IReadOnlyList<int> counts)
        {
            foreach ((int id, int count) in ids.Zip(counts))
            {
                totals[id] = totals.GetValueOrDefault(id) + count;
            }
        }
    }

    /// <summary>A mutant to test.</summary>
    /// <param name="Mutant">The mutant.</param>
    /// <param name="TestIds">The ids of <paramref name="Covering"/>.</param>
    /// <param name="BaselineTime">How long the covering tests take without a mutant.</param>
    /// <param name="Covering">The tests to run, fastest first within each group of likely killers (see <see cref="TestOrder"/>).</param>
    /// <param name="Stages">Where each run request ends in <paramref name="TestIds"/> (see <see cref="TestStages.Split"/>).</param>
    /// <param name="HitLimit">The hit limit; 0 for none.</param>
    /// <param name="FreshHost">Whether the mutant needs a new process.</param>
    internal sealed record Job(Mutant Mutant, IReadOnlyList<string> TestIds, TimeSpan BaselineTime, IReadOnlyList<TestCoverage> Covering, IReadOnlyList<int> Stages, int HitLimit, bool FreshHost)
    {
        /// <summary>The tests whose changes make the verdict out of date.</summary>
        public IReadOnlyList<TestCoverage> DependsOn { get; init; } = Covering;

        /// <summary>The job with only those of its tests that are in <paramref name="tests"/>. Its verdict still depends on all of them: a change can make another one reach the mutant.</summary>
        internal Job Only(IReadOnlySet<string> tests)
        {
            TestCoverage[] covering = [.. Covering.Where(t => tests.Contains(t.TestId))];
            if (covering.Length == 0 || covering.Length == Covering.Count)
            {
                return this;
            }

            Mutant.CoveringTests = covering.Length;
            return this with
            {
                TestIds = [.. covering.Select(t => t.TestId)],
                BaselineTime = Sum(covering),
                Covering = covering,
                Stages = [.. Stages.Select(end => Covering.Take(end).Count(t => tests.Contains(t.TestId))).Where(end => end > 0).Distinct()],
            };
        }

        /// <summary>The tests of each run request, without those that <paramref name="keep"/> refuses.</summary>
        internal IReadOnlyList<IReadOnlyList<string>> Requests(Func<string, bool> keep) =>
            [.. Stages.Select((end, i) => TestIds.Take(end).Skip(i == 0 ? 0 : Stages[i - 1]).Where(keep).ToArray()).Where(ids => ids.Length > 0)];
    }
}
