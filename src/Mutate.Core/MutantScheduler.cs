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
}

/// <summary>Progress after each tested mutant.</summary>
/// <param name="Done">Mutants tested so far.</param>
/// <param name="Total">Mutants that need a test run.</param>
/// <param name="Last">The mutant just finished.</param>
public sealed record SchedulerProgress(int Done, int Total, Mutant Last);

/// <summary>What a scheduling run did.</summary>
/// <param name="Tests">Tests found by the coverage pass.</param>
/// <param name="CoverageTime">Time spent on the coverage pass.</param>
/// <param name="MutantTime">Time spent running tests against mutants.</param>
/// <param name="Tested">Mutants that had tests run against them.</param>
public sealed record SchedulerResult(int Tests, TimeSpan CoverageTime, TimeSpan MutantTime, int Tested);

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
        CoverageResult coverage = await runner.RunCoveragePassAsync(cancellationToken).ConfigureAwait(false);
        TimeSpan coverageTime = Stopwatch.GetElapsedTime(start);

        string[] failing = [.. coverage.Tests.Where(t => !t.Passed).Select(t => t.DisplayName)];
        if (failing.Length > 0)
        {
            throw new BaselineFailedException(failing);
        }

        List<Job> jobs = Plan(mutants, coverage);
        start = Stopwatch.GetTimestamp();
        int done = 0;
        await Parallel.ForEachAsync(
            jobs,
            new ParallelOptions { MaxDegreeOfParallelism = options.Concurrency, CancellationToken = cancellationToken },
            async (job, token) =>
            {
                TimeSpan limit = TimeSpan.FromTicks((long)(job.BaselineTime.Ticks * options.TimeoutFactor)) + options.TimeoutBase;
                MutantRunResult result = await runner.RunMutantAsync(job.Mutant.Id, job.TestIds, limit, job.Mutant.RunsOncePerProcess, token).ConfigureAwait(false);
                job.Mutant.Status = result.Status;
                job.Mutant.KillingTest = result.KillingTestId;
                job.Mutant.TestMilliseconds = result.Duration.TotalMilliseconds;
                job.Mutant.StatusReason = result.Status switch
                {
                    MutantStatus.Timeout => $"Did not finish within {limit.TotalMilliseconds:0} ms.",
                    MutantStatus.RuntimeError => "The test host failed without reporting a test result.",
                    _ => null,
                };
                progress?.Report(new SchedulerProgress(Interlocked.Increment(ref done), jobs.Count, job.Mutant));
            }).ConfigureAwait(false);

        return new SchedulerResult(coverage.Tests.Count, coverageTime, Stopwatch.GetElapsedTime(start), jobs.Count);
    }

    /// <summary>
    /// Pairs each pending mutant with the tests that reach it, fastest first, and marks the rest
    /// <see cref="MutantStatus.NoCoverage"/>. Mutants reached outside any test get every test. Longest jobs go
    /// first so a slow mutant does not finish the run alone. A mutant that runs once per process and was reached at
    /// all gets every test, in a fresh host.
    /// </summary>
    internal static List<Job> Plan(IReadOnlyList<Mutant> mutants, CoverageResult coverage)
    {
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
        var jobs = new List<Job>();
        foreach (Mutant mutant in mutants)
        {
            if (mutant.Status != MutantStatus.Pending)
            {
                continue;
            }

            bool reached = staticIds.Contains(mutant.Id) || byMutant.ContainsKey(mutant.Id);
            // Code that runs once per process ran during whichever test touched its type first, so per-test
            // coverage says little about it: in a fresh process any test that touches the type runs it again.
            IReadOnlyList<TestCoverage> tests = staticIds.Contains(mutant.Id) || (reached && mutant.RunsOncePerProcess)
                ? coverage.Tests
                : byMutant.TryGetValue(mutant.Id, out List<TestCoverage>? covering) ? covering : [];
            mutant.CoveringTests = tests.Count;
            if (tests.Count == 0)
            {
                mutant.Status = MutantStatus.NoCoverage;
                mutant.StatusReason = "No test reaches this code.";
                continue;
            }

            TestCoverage[] ordered = [.. tests.OrderBy(t => t.Duration).ThenBy(t => t.TestId, StringComparer.Ordinal)];
            jobs.Add(new Job(mutant, [.. ordered.Select(t => t.TestId)], ordered.Aggregate(TimeSpan.Zero, (sum, t) => sum + t.Duration)));
        }

        jobs.Sort((a, b) => b.BaselineTime.CompareTo(a.BaselineTime));
        return jobs;
    }

    internal sealed record Job(Mutant Mutant, IReadOnlyList<string> TestIds, TimeSpan BaselineTime);
}
