using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace MutateNet.Core;

/// <summary>What <c>--audit</c> found about one verdict.</summary>
public enum AuditOutcome
{
    /// <summary>With every test in a fresh process the mutant ends the same way: found by the tests, or not.</summary>
    Agrees = 0,

    /// <summary>It ends the other way, two times out of two.</summary>
    Differs,

    /// <summary>It ended the other way once and the same way once: the tests do not always do the same.</summary>
    Unsteady,
}

/// <summary>One mutant that <c>--audit</c> tested again.</summary>
/// <param name="Id">The mutant's id in the report.</param>
/// <param name="File">Its file.</param>
/// <param name="Line">Its line.</param>
/// <param name="Mutator">Its mutator.</param>
/// <param name="Status">The verdict of the run.</param>
/// <param name="Reused">Whether that verdict came from an earlier run.</param>
/// <param name="AuditStatus">How it ended with every test in a fresh process.</param>
/// <param name="Outcome">Whether the two say the same.</param>
/// <param name="KillingTest">The test that failed in the audit, if one did.</param>
public sealed record AuditedMutant(int Id, string File, int Line, string Mutator, MutantStatus Status, bool Reused, MutantStatus AuditStatus, AuditOutcome Outcome, string? KillingTest);

/// <summary>What <c>--audit</c> did. The verdicts and the score stay as they are.</summary>
/// <param name="Percent">The share of the mutants it was asked to test again.</param>
/// <param name="Mutants">The mutants it tested, by id.</param>
public sealed record AuditReport(double Percent, IReadOnlyList<AuditedMutant> Mutants)
{
    /// <summary>Why it tested fewer mutants than it was asked to, or none; null when it tested them all.</summary>
    public string? Problem { get; init; }

    /// <summary>Tests that fail or do not finish in a fresh process with every other test and no mutant: the audit left them out.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>How long it took.</summary>
    public double Milliseconds { get; init; }

    /// <summary>The mutants whose verdict it could not repeat.</summary>
    [JsonIgnore]
    public IEnumerable<AuditedMutant> Findings => Mutants.Where(m => m.Outcome != AuditOutcome.Agrees);

    /// <summary>What it found, in one line.</summary>
    [JsonIgnore]
    public string Summary
    {
        get
        {
            int differ = Mutants.Count(m => m.Outcome == AuditOutcome.Differs);
            int unsteady = Mutants.Count(m => m.Outcome == AuditOutcome.Unsteady);
            string text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Mutants.Count} mutants tested again with every test in a fresh process, {Mutants.Count(m => m.Reused)} of them with a verdict from an earlier run: ")
                + (differ + unsteady == 0 ? "no difference." : $"{differ} ended differently{(unsteady > 0 ? $", {unsteady} not the same way each time" : "")}.");
            if (LeftOut.Count > 0)
            {
                text += $" Left out, because they fail without a mutant too: {string.Join(", ", LeftOut.Take(5))}{(LeftOut.Count > 5 ? ", ..." : "")}.";
            }

            return Problem is null ? text : $"{text} {Problem}";
        }
    }

    /// <summary>The reports of several runs as one; null when none was audited.</summary>
    /// <param name="reports">Each run's report, with the number to add to its ids.</param>
    public static AuditReport? Combine(IEnumerable<(AuditReport? Report, int Offset)> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        (AuditReport Report, int Offset)[] all = [.. reports.Where(r => r.Report is not null).Select(r => (r.Report!, r.Offset))];
        return all.Length == 0 ? null : new AuditReport(all.Max(r => r.Report.Percent), [.. all.SelectMany(r => r.Report.Mutants.Select(m => m with { Id = m.Id + r.Offset }))])
        {
            Problem = string.Join(" ", all.Select(r => r.Report.Problem).OfType<string>().Distinct(StringComparer.Ordinal)) is { Length: > 0 } problem ? problem : null,
            LeftOut = [.. all.SelectMany(r => r.Report.LeftOut).Distinct(StringComparer.Ordinal)],
            Milliseconds = all.Sum(r => r.Report.Milliseconds),
        };
    }
}

/// <summary>
/// Tests a share of the mutants again (<c>--audit</c>) without anything that makes a run fast: every test instead of those that the
/// coverage pass saw, a fresh process instead of a warm one, and no verdict from an earlier run. So it finds a verdict that one of these
/// got wrong. It changes no verdict; one that it could not repeat is not kept for the next run.
/// </summary>
internal static class VerdictAudit
{
    /// <summary>The mutants to test again: the share of each outcome, reused and new ones apart, at least one of each.</summary>
    public static IReadOnlyList<Mutant> Pick(IEnumerable<Mutant> mutants, double percent, Random random) =>
        [.. mutants
            .Where(m => m.Status is not (MutantStatus.Pending or MutantStatus.CompileError or MutantStatus.Ignored or MutantStatus.Unconfirmed))
            .GroupBy(m => (m.Status, m.Reused))
            .SelectMany(g =>
            {
                Mutant[] group = [.. g];
                random.Shuffle(group);
                return group.Take((int)Math.Ceiling(group.Length * percent / 100));
            })
            .OrderBy(m => m.Id)];

    /// <summary>Whether two outcomes say the same about the tests: they noticed the mutant, or did not.</summary>
    public static bool Agree(MutantStatus one, MutantStatus other) => Group(one) == Group(other);

    private static int Group(MutantStatus status) => status switch
    {
        MutantStatus.Killed or MutantStatus.HitLimit or MutantStatus.Timeout => 0,
        MutantStatus.Survived or MutantStatus.NoCoverage => 1,
        _ => 2,
    };

    /// <param name="mutants">The mutants of the run, with their verdicts.</param>
    /// <param name="runner">What runs the tests.</param>
    /// <param name="tests">Every test, by id.</param>
    /// <param name="hitLimit">The hit limit of a mutant when every test runs.</param>
    /// <param name="overhead">The fixed cost of a request.</param>
    /// <param name="concurrency">How many mutants to test at once.</param>
    /// <param name="options">The options of the run.</param>
    /// <param name="cancellationToken">Ends the audit; it reports what it has.</param>
    public static async Task<AuditReport> RunAsync(
        IReadOnlyList<Mutant> mutants, ITestRunner runner, IReadOnlyDictionary<string, TestCoverage> tests, Func<Mutant, int> hitLimit, TimeSpan overhead, int concurrency, SchedulerOptions options, CancellationToken cancellationToken)
    {
        long started = options.Clock.GetTimestamp();
        IReadOnlyList<Mutant> picked = Pick(mutants, options.AuditPercent, options.Random);
        var audited = new ConcurrentBag<AuditedMutant>();
        string[] leftOut = [];
        string? problem = null;
        if (picked.Count > 0)
        {
            try
            {
                TimeSpan Limit(IEnumerable<string> ids, bool hitLimited) => options.TimeLimit(ids.Aggregate(overhead, (sum, id) => sum + tests[id].Duration), hitLimited);

                var look = new SecondLook(runner, tests, overhead, options);

                // Tests that only pass on their own, or in a process that is warm, would blame the mutant.
                (IReadOnlySet<string> failing, IReadOnlySet<string> unfinished) = await KillConfirmation.CheckAsync(runner, [.. tests.Keys], ids => Limit(ids, hitLimited: false), runs: 1, cancellationToken);
                leftOut = [.. failing.Concat(unfinished).Select(id => tests[id].DisplayName).Order(StringComparer.Ordinal)];
                string[] all = [.. tests.Values.Where(t => !failing.Contains(t.TestId) && !unfinished.Contains(t.TestId)).OrderBy(t => t.Duration).ThenBy(t => t.TestId, StringComparer.Ordinal).Select(t => t.TestId)];
                if (all.Length == 0)
                {
                    problem = "No test passes in a fresh process without a mutant, so nothing could be checked.";
                }
                else
                {
                    await Parallel.ForEachAsync(picked, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = cancellationToken }, async (mutant, token) =>
                    {
                        MutantRunResult first = await TestAsync(mutant, token);
                        MutantRunResult last = first;
                        var outcome = AuditOutcome.Agrees;
                        if (!Agree(first.Status, mutant.Status))
                        {
                            last = await TestAsync(mutant, token);
                            outcome = Agree(last.Status, mutant.Status) ? AuditOutcome.Unsteady : AuditOutcome.Differs;
                        }

                        // What stops the run may stop the tests too, and then says nothing about the mutant.
                        token.ThrowIfCancellationRequested();
                        MutantRunResult shown = outcome == AuditOutcome.Unsteady ? first : last;
                        audited.Add(new AuditedMutant(mutant.Id, mutant.FilePath, mutant.Location.StartLine, mutant.MutatorId, mutant.Status, mutant.Reused, shown.Status, outcome,
                            shown.KillingTestId is { } killer ? tests.GetValueOrDefault(killer)?.DisplayName ?? killer : null));
                        if (outcome != AuditOutcome.Agrees)
                        {
                            options.Cache?.Forget(mutant);
                        }
                    });
                }

                async Task<MutantRunResult> TestAsync(Mutant mutant, CancellationToken token)
                {
                    int limit = hitLimit(mutant);
                    if (PausedLook.Found(mutant))
                    {
                        // Without the pauses it would be luck again.
                        return await new PausedLook(runner).LookAsync(mutant.Id, all, look.TimeLimit(all, limit > 0), limit, token);
                    }

                    MutantRunResult result = await runner.RunMutantAsync(mutant.Id, all, Limit(all, limit > 0), freshHost: true, limit, token);
                    return SecondLook.IsStop(result.Status) ? await look.LookAsync(mutant, [all], limit, freshHost: true, result, token) : result;
                }
            }
            catch (NotEnoughMemoryException ex)
            {
                problem = $"The audit ended early: {ex.Message}";
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                problem = "The audit was stopped before its end.";
            }
        }

        return new AuditReport(options.AuditPercent, [.. audited.OrderBy(m => m.Id)])
        {
            Problem = problem,
            LeftOut = leftOut,
            Milliseconds = options.Clock.GetElapsedTime(started).TotalMilliseconds,
        };
    }
}
