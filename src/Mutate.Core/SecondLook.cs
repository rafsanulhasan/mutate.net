using System.Collections.Concurrent;

namespace MutateNet.Core;

/// <summary>
/// The second look at a mutant that a limit stopped. A stop proves nothing by itself: the machine may have been slow, or the mutant may
/// only have made a loop longer. So its tests run again with higher limits, and the mutant counts as found by the tests only when it is
/// stopped again and the same tests end without it.
/// </summary>
/// <param name="runner">What runs the tests.</param>
/// <param name="tests">Every test, by id.</param>
/// <param name="overhead">The fixed cost of a request.</param>
/// <param name="options">The options of the run.</param>
internal sealed class SecondLook(ITestRunner runner, IReadOnlyDictionary<string, TestCoverage> tests, TimeSpan overhead, SchedulerOptions options)
{
    /// <summary>How many times longer the time limit is for a mutant that the clock stopped.</summary>
    private const int TimeFactor = 2;

    /// <summary>A mutant has at least this many times the time that its tests took without it a moment ago.</summary>
    private const int BaselineFactor = 3;

    /// <summary>
    /// The most time that a loop gets to end, beside the time of its tests: enough for 100 million simple passes in C#, and some 10 million
    /// in Python. The usual time limit is for tests that wait for something, and those do not go past a hit limit.
    /// </summary>
    internal static readonly TimeSpan LoopTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the tests may take without the mutant to say how slow the machine is right now. A new process on a busy machine can need longer
    /// than the mutant's own limit, which is no sign that the tests hang.
    /// </summary>
    private static readonly TimeSpan s_baselineTime = TimeSpan.FromSeconds(30);

    // Without a mutant: how long the same tests take, or null when they fail or do not end. By the ids of the tests.
    private readonly ConcurrentDictionary<string, Lazy<Task<TimeSpan?>>> _baselines = new(StringComparer.Ordinal);

    /// <summary>Whether a limit stopped the mutant.</summary>
    public static bool IsStop(MutantStatus status) => status is MutantStatus.Timeout or MutantStatus.HitLimit;

    private TimeSpan Margin(MutantStatus stop) =>
        stop == MutantStatus.HitLimit && options.TimeoutBase > LoopTime ? LoopTime : options.TimeoutBase;

    /// <summary>
    /// The time limit of the second look. Only the limit that stopped the mutant has to be higher: one that the hit limit stopped gets no
    /// more time, and at most <see cref="LoopTime"/> beside its tests. A loop that builds a longer and longer text can take minutes to reach
    /// the raised hit limit, and the clock then says the same.
    /// </summary>
    internal TimeSpan TimeLimit(IEnumerable<string> testIds, bool hitLimited, MutantStatus stop = MutantStatus.Timeout)
    {
        TimeSpan baseline = testIds.Aggregate(overhead, (sum, id) => sum + (tests.GetValueOrDefault(id)?.Duration ?? TimeSpan.Zero));
        TimeSpan ofTests = options.TimeLimit(baseline, hitLimited: false) - options.TimeoutBase;
        if (stop == MutantStatus.HitLimit)
        {
            return ofTests + Margin(stop);
        }

        TimeSpan limit = TimeFactor * (ofTests + (options.SecondLookBase ?? options.TimeoutBase));
        return hitLimited && options.LoopDetection == LoopDetection.HitLimit ? Durations.Max(limit, options.TimeLimit(baseline, hitLimited)) : limit;
    }

    /// <summary>
    /// The verdict of a mutant that ends in a deadlock and nothing else. A <c>ConfigureAwait</c> mutant changes where the code goes on, and
    /// only a test that checks this finds it (docs/configure-await.md). A test that happens to block the context proves nothing about that,
    /// so the mutant survives. This is the only place that decides it.
    /// </summary>
    internal static MutantRunResult Judge(Mutant mutant, MutantRunResult result) =>
        result.Status == MutantStatus.Timeout && mutant.MutatorId.StartsWith("async.configure-await-", StringComparison.Ordinal)
            ? result with { Status = MutantStatus.Survived, Reason = "Its tests only wait forever; none checks where the code goes on after the await." }
            : result;

    /// <summary>
    /// Tests a stopped mutant again. The result is the first status when it is stopped again, <see cref="MutantStatus.Killed"/> or
    /// <see cref="MutantStatus.Survived"/> when its tests end now, and <see cref="MutantStatus.Unconfirmed"/> when there is no clear answer.
    /// </summary>
    /// <param name="mutant">The mutant.</param>
    /// <param name="stages">Its tests, in the run requests to make: the next one only when every test of the one before passed.</param>
    /// <param name="hitLimit">Its hit limit the first time; 0 for none.</param>
    /// <param name="freshHost">Whether it needs a new process.</param>
    /// <param name="first">How it was stopped.</param>
    /// <param name="cancellationToken">Gives it up.</param>
    public async Task<MutantRunResult> LookAsync(Mutant mutant, IReadOnlyList<IReadOnlyList<string>> stages, int hitLimit, bool freshHost, MutantRunResult first, CancellationToken cancellationToken)
    {
        int raised = SchedulerOptions.RaisedHitLimit(hitLimit);
        TimeSpan total = first.Duration;
        string? unclear = null;
        foreach (IReadOnlyList<string> testIds in stages)
        {
            TimeSpan limit = TimeLimit(testIds, hitLimit > 0, first.Status);
            MutantRunResult again = await RunAsync(testIds, limit);
            if (again.Status == MutantStatus.Timeout)
            {
                // The clock says something only when the same tests end in time without the mutant, on the same busy machine.
                if (await BaselineAsync(testIds, Durations.Max(BaselineFactor * limit, s_baselineTime), cancellationToken) is not { } baseline)
                {
                    unclear ??= "Its tests do not pass in time without the mutant either.";
                    continue;
                }

                // A loop has had its chance when it ran for a good while longer than its tests take now. Tests that wait get more room.
                bool tooShort = first.Status == MutantStatus.HitLimit ? limit - baseline < LoopTime / 2 : BaselineFactor * baseline > limit;
                if (tooShort)
                {
                    again = await RunAsync(testIds, (BaselineFactor * baseline) + Margin(first.Status));
                }
            }

            switch (again.Status)
            {
                case MutantStatus.Timeout or MutantStatus.HitLimit:
                    return Judge(mutant, first with { Duration = total, Reason = $"{first.Reason} A second look with higher limits confirmed it.".TrimStart() });
                case MutantStatus.Killed:
                    return again with { Duration = total };
                case MutantStatus.Survived:
                    break;
                default:
                    unclear ??= $"The test process failed in the second look. {again.Reason}".TrimEnd();
                    break;
            }
        }

        return unclear is null
            ? new MutantRunResult(MutantStatus.Survived, null, total, $"A limit stopped it at first, but with higher limits every test passed. {first.Reason}".TrimEnd())
            : Unconfirmed(first with { Duration = total }, unclear);

        async Task<MutantRunResult> RunAsync(IReadOnlyList<string> testIds, TimeSpan time)
        {
            // After a stop by the clock the process is gone anyway, and a new one leaves no doubt about what ran in it before.
            MutantRunResult result = await runner.LookAgainAsync(mutant.Id, testIds, time, freshHost || first.Status == MutantStatus.Timeout, raised, cancellationToken);
            total += result.Duration;
            return result;
        }
    }

    /// <summary>A stop without a clear answer.</summary>
    public static MutantRunResult Unconfirmed(MutantRunResult first, string why) =>
        first with { Status = MutantStatus.Unconfirmed, KillingTestId = null, Reason = $"{first.Reason} {why}" };

    private Task<TimeSpan?> BaselineAsync(IReadOnlyList<string> testIds, TimeSpan limit, CancellationToken cancellationToken) =>
        _baselines.GetOrAdd(string.Join('\n', testIds.Order(StringComparer.Ordinal)), _ => new Lazy<Task<TimeSpan?>>(async () =>
        {
            MutantRunResult result = await runner.RunMutantAsync(KillConfirmation.NoMutant, testIds, limit, freshHost: true, hitLimit: 0, cancellationToken);
            return result.Status == MutantStatus.Survived ? result.Duration : null;
        })).Value;
}

/// <summary>What the second look at the stopped mutants found (docs/loop-detection.md).</summary>
/// <param name="Looked">Mutants that a limit had stopped.</param>
/// <param name="Confirmed">Stopped again: they count as killed.</param>
/// <param name="Killed">Killed by a test this time.</param>
/// <param name="Survived">Every test passed this time.</param>
/// <param name="Unconfirmed">No clear answer: outside the score.</param>
/// <param name="Time">How long it took.</param>
public sealed record SecondLookResult(int Looked, int Confirmed, int Killed, int Survived, int Unconfirmed, TimeSpan Time)
{
    /// <summary>The second looks of several runs together; null when none had any.</summary>
    /// <param name="results">One entry for each run.</param>
    internal static SecondLookResult? Combine(IEnumerable<SecondLookResult?> results)
    {
        SecondLookResult[] looks = [.. results.OfType<SecondLookResult>()];
        return looks.Length == 0 ? null : new SecondLookResult(
            looks.Sum(l => l.Looked),
            looks.Sum(l => l.Confirmed),
            looks.Sum(l => l.Killed),
            looks.Sum(l => l.Survived),
            looks.Sum(l => l.Unconfirmed),
            TimeSpan.FromTicks(looks.Sum(l => l.Time.Ticks)));
    }
}
