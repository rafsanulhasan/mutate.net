using System.Diagnostics;

namespace MutateNet.Core;

/// <summary>Settings for <see cref="MutantScheduler"/>.</summary>
public sealed class SchedulerOptions
{
    /// <summary>How many mutants run at once. Match the runner's host count.</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>A mutant's limit is its covering tests' baseline time times this, plus <see cref="TimeoutBase"/>.</summary>
    public double TimeoutFactor { get; init; } = 1.5;

    /// <summary>Added to every mutant's limit, to absorb start-up and scheduling noise.</summary>
    public TimeSpan TimeoutBase { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A mutant's hit limit is the number of times the coverage pass reached its code times this, and at least
    /// <see cref="HitLimitFloor"/>. Past the limit the run stops and the mutant is a <see cref="MutantStatus.Timeout"/>
    /// at once (an endless loop), instead of at the time limit. 0 turns the hit limit off. Every language's runner
    /// counts hits.
    /// </summary>
    public double HitLimitFactor { get; init; } = 100;

    /// <summary>The lowest hit limit, so code the coverage pass reached only a few times still has room to run.</summary>
    public int HitLimitFloor { get; init; } = 1000;

    /// <summary>Earlier verdicts to reuse, and to update with this run's; null runs every mutant.</summary>
    public ResultCache? Cache { get; init; }

    /// <summary>
    /// Mutants to test when no cached verdict applies, given the tests that cover them; the rest become
    /// <see cref="MutantStatus.Ignored"/> with <see cref="OutOfScopeReason"/>. Null tests every mutant. Used by <c>--since</c>.
    /// </summary>
    public Func<Mutant, IReadOnlyList<TestCoverage>, bool>? InScope { get; init; }

    /// <summary>The status reason given to mutants <see cref="InScope"/> leaves out.</summary>
    public string OutOfScopeReason { get; init; } = "Out of scope for this run.";

    /// <summary>
    /// Don't test static mutants (<see cref="Mutant.Static"/>): a reached one becomes <see cref="MutantStatus.Ignored"/>
    /// with <see cref="IgnoredStaticReason"/>, so it leaves the score. <c>--ignore-static</c>.
    /// </summary>
    public bool IgnoreStatic { get; init; }

    /// <summary>The status reason of a static mutant that <see cref="IgnoreStatic"/> leaves out.</summary>
    public const string IgnoredStaticReason = "static mutant (--ignore-static)";
}

/// <summary>Progress after each tested mutant.</summary>
/// <param name="Done">Mutants tested so far.</param>
/// <param name="Total">Mutants that need a test run.</param>
/// <param name="Last">The mutant just finished; null in the first report, made when the mutants start (after the coverage pass).</param>
public sealed record SchedulerProgress(int Done, int Total, Mutant? Last);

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

    /// <summary>Allocations and CPU time of this process during the coverage pass (test hosts not included).</summary>
    public ResourceUse? CoverageUse { get; init; }

    /// <summary>Allocations and CPU time of this process while testing mutants (test hosts not included).</summary>
    public ResourceUse? MutantUse { get; init; }
}

/// <summary>Thrown when tests fail with no mutant active: mutation results would mean nothing.</summary>
public sealed class BaselineFailedException(IReadOnlyList<string> failingTests)
    : Exception("Tests fail without any mutant active: " + string.Join(", ", failingTests.Take(10)) + (failingTests.Count > 10 ? ", ..." : ""))
{
    /// <summary>The tests that failed.</summary>
    public IReadOnlyList<string> FailingTests { get; } = failingTests;
}

/// <summary>
/// Decides which tests run against which mutant and records the outcomes on the mutants. Runs the coverage
/// pass once, marks mutants no test reaches as <see cref="MutantStatus.NoCoverage"/>, then runs each covered
/// mutant's tests (fastest first) through the runner, several mutants at a time.
/// </summary>
public static class MutantScheduler
{
    /// <summary>Tests every <see cref="MutantStatus.Pending"/> mutant in <paramref name="mutants"/>.</summary>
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

        long start = Stopwatch.GetTimestamp();
        ResourceUse before = ResourceUse.Now();
        CoverageResult coverage = await runner.RunCoveragePassAsync(cancellationToken).ConfigureAwait(false);
        TimeSpan coverageTime = Stopwatch.GetElapsedTime(start);
        ResourceUse coverageUse = ResourceUse.Now() - before;

        if (coverage.Tests.Count == 0 && coverage.Discovered > 0)
        {
            throw new NoTestsSelectedException(coverage.Discovered);
        }

        string[] failing = [.. coverage.Tests.Where(t => !t.Passed).Select(t => t.DisplayName)];
        if (failing.Length > 0)
        {
            throw new BaselineFailedException(failing);
        }

        Dictionary<string, string> names = coverage.Tests.ToDictionary(t => t.TestId, t => t.DisplayName, StringComparer.Ordinal);
        (List<Job> jobs, int reused, int outOfScope, int staticIgnored) = Plan(mutants, coverage, options);
        start = Stopwatch.GetTimestamp();
        before = ResourceUse.Now();
        int done = 0;
        progress?.Report(new SchedulerProgress(0, jobs.Count, null));
        await Parallel.ForEachAsync(
            jobs,
            new ParallelOptions { MaxDegreeOfParallelism = options.Concurrency, CancellationToken = cancellationToken },
            async (job, token) =>
            {
                TimeSpan limit = TimeSpan.FromTicks((long)((job.BaselineTime + coverage.RunOverhead).Ticks * options.TimeoutFactor)) + options.TimeoutBase;
                MutantRunResult result = await runner.RunMutantAsync(job.Mutant.Id, job.TestIds, limit, job.FreshHost, job.HitLimit, token).ConfigureAwait(false);
                job.Mutant.Status = result.Status;
                job.Mutant.KillingTest = result.KillingTestId is { } killer && names.TryGetValue(killer, out string? name) ? name : result.KillingTestId;
                job.Mutant.TestMilliseconds = result.Duration.TotalMilliseconds;
                job.Mutant.StatusReason = result.Status switch
                {
                    MutantStatus.Timeout => result.Reason ?? $"Did not finish within {limit.TotalMilliseconds:0} ms.",
                    MutantStatus.RuntimeError => "The test host failed without reporting a test result.",
                    _ => null,
                };
                options.Cache?.Record(job.Mutant, job.Covering);
                progress?.Report(new SchedulerProgress(Interlocked.Increment(ref done), jobs.Count, job.Mutant));
            }).ConfigureAwait(false);

        Job[] statics = [.. jobs.Where(j => j.Mutant.Static)];
        return new SchedulerResult(coverage.Tests.Count, coverageTime, Stopwatch.GetElapsedTime(start), jobs.Count, reused, outOfScope)
        {
            StaticTested = statics.Length,
            StaticTime = TimeSpan.FromMilliseconds(statics.Sum(j => j.Mutant.TestMilliseconds ?? 0)),
            StaticIgnored = staticIgnored,
            CoverageUse = coverageUse,
            MutantUse = ResourceUse.Now() - before,
        };
    }

    /// <summary>
    /// Pairs each pending mutant with the tests that reach it, fastest first, and marks the rest
    /// <see cref="MutantStatus.NoCoverage"/>. Mutants reached outside any test get every test. Longest jobs go
    /// first so a slow mutant does not finish the run alone. A mutant that runs once per process and was reached at
    /// all gets every test, in a fresh host. A mutant the coverage pass reached only outside any test is static too
    /// (<see cref="Mutant.Static"/>); with <see cref="SchedulerOptions.IgnoreStatic"/> reached static mutants are ignored.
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
                    byMutant[id] = list = [];
                }

                list.Add(test);
            }
        }

        var staticIds = new HashSet<int>(coverage.StaticMutantIds);
        Dictionary<int, long>? hitCounts = HitCounts(coverage);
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

            // Code that runs once per process ran during whichever test touched its type first, so per-test
            // coverage says little about it: in a fresh process any test that touches the type runs it again.
            IReadOnlyList<TestCoverage> tests = atLoad || (reached && mutant.Static)
                ? coverage.Tests
                : byMutant.TryGetValue(mutant.Id, out List<TestCoverage>? covering) ? covering : [];
            mutant.CoveringTests = tests.Count;
            if (tests.Count == 0 && options.InScope is { } scope && !scope(mutant, tests))
            {
                mutant.Status = MutantStatus.Ignored;
                mutant.StatusReason = options.OutOfScopeReason;
                outOfScope++;
                continue;
            }

            if (tests.Count == 0)
            {
                mutant.Status = MutantStatus.NoCoverage;
                mutant.StatusReason = "No test reaches this code.";
                continue;
            }

            if (options.IgnoreStatic && mutant.Static)
            {
                mutant.Status = MutantStatus.Ignored;
                mutant.StatusReason = SchedulerOptions.IgnoredStaticReason;
                staticIgnored++;
                continue;
            }

            if (options.Cache is { } cache && cache.TryReuse(mutant, tests, out MutantStatus status, out string? killingTest, out string? reason))
            {
                mutant.Status = status;
                mutant.KillingTest = killingTest;
                mutant.StatusReason = reason;
                mutant.Reused = true;
                reused++;
                continue;
            }

            if (options.InScope is { } inScope && !inScope(mutant, tests))
            {
                mutant.Status = MutantStatus.Ignored;
                mutant.StatusReason = options.OutOfScopeReason;
                outOfScope++;
                continue;
            }

            TestCoverage[] ordered = [.. tests.OrderBy(t => t.Duration).ThenBy(t => t.TestId, StringComparer.Ordinal)];
            int hitLimit = hitCounts is null ? 0 : HitLimit(hitCounts.GetValueOrDefault(mutant.Id), options);
            // Code reached at load time (static, or also by tests) only runs again with the mutant active in a new process.
            jobs.Add(new Job(mutant, [.. ordered.Select(t => t.TestId)], ordered.Aggregate(TimeSpan.Zero, (sum, t) => sum + t.Duration), ordered, hitLimit, FreshHost: mutant.Static || atLoad));
        }

        jobs.Sort((a, b) => b.BaselineTime.CompareTo(a.BaselineTime));
        return (jobs, reused, outOfScope, staticIgnored);
    }

    /// <summary>The hit limit for a mutant the coverage pass reached <paramref name="hits"/> times; 0 when the limit is off.</summary>
    internal static int HitLimit(long hits, SchedulerOptions options)
    {
        if (options.HitLimitFactor <= 0)
        {
            return 0;
        }

        double limit = Math.Max(options.HitLimitFloor, hits * options.HitLimitFactor);
        return limit >= int.MaxValue ? int.MaxValue : Math.Max(1, (int)limit);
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
            for (int i = 0; i < ids.Count && i < counts.Count; i++)
            {
                totals[ids[i]] = totals.GetValueOrDefault(ids[i]) + counts[i];
            }
        }
    }

    internal sealed record Job(Mutant Mutant, IReadOnlyList<string> TestIds, TimeSpan BaselineTime, IReadOnlyList<TestCoverage> Covering, int HitLimit = 0, bool FreshHost = false);
}
