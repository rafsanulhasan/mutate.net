namespace MutateNet.Core;

/// <summary>
/// Counts per outcome and the scores derived from them. A mutant counts when the tests killed it, did not kill it, or did not end with it
/// (a timeout or a hit limit that a second look confirmed, which is as good as killed). Unconfirmed stops, compile errors, runtime errors
/// and ignored mutants say nothing about the tests, so they are counted on their own and are in neither the total nor the score.
/// </summary>
/// <param name="Killed">A test failed.</param>
/// <param name="Survived">Every test passed.</param>
/// <param name="Timeout">Stopped by the clock.</param>
/// <param name="HitLimit">Stopped by the hit limit.</param>
/// <param name="NoCoverage">No test reaches it.</param>
/// <param name="CompileError">It does not compile.</param>
/// <param name="RuntimeError">The test process failed.</param>
/// <param name="Ignored">Left out.</param>
/// <param name="Pending">Not tested yet.</param>
/// <param name="Unconfirmed">Stopped by a limit, without a clear answer in the second look.</param>
/// <param name="ScoringRule">
/// The rule the scores follow: <see cref="StopsCount"/> since 1.0.0-preview9; <see cref="StopsLeftOut"/>, or 0 in a report that does not
/// say, before. Reports from before had no second look, so they keep their rule and their score.
/// </param>
public readonly record struct MutationScore(
    int Killed,
    int Survived,
    int Timeout,
    int HitLimit,
    int NoCoverage,
    int CompileError,
    int RuntimeError,
    int Ignored,
    int Pending,
    int Unconfirmed,
    int ScoringRule)
{
    /// <summary>Up to 1.0.0-preview8: timeouts and hit limits are not in the total or the score.</summary>
    public const int StopsLeftOut = 1;

    /// <summary>Since 1.0.0-preview9: confirmed timeouts and hit limits count as killed.</summary>
    public const int StopsCount = 2;

    /// <summary>The confirmed timeouts and hit limits, when they count.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Stopped => ScoringRule >= StopsCount ? Timeout + HitLimit : 0;

    /// <summary>What the tests found: the killed mutants and, when they count, the stopped ones.</summary>
    public int Detected => Killed + Stopped;

    /// <summary>The mutants that count: detected, survived, without coverage, and still to be tested.</summary>
    public int Total => Detected + Survived + NoCoverage + Pending;

    /// <summary>The rest: unconfirmed stops, compile errors, runtime errors and ignored mutants, and every stop by the old rule.</summary>
    public int NotCounted => Timeout + HitLimit - Stopped + Unconfirmed + CompileError + RuntimeError + Ignored;

    /// <summary>Detected over detected, survived and without coverage, as a percentage; null when there are none.</summary>
    public double? Score
    {
        get
        {
            int tested = Detected + Survived + NoCoverage;
            return tested == 0 ? null : 100.0 * Detected / tested;
        }
    }

    /// <summary>Detected over detected and survived, as a percentage; null when no test reaches a mutant.</summary>
    public double? CoveredScore
    {
        get
        {
            int covered = Detected + Survived;
            return covered == 0 ? null : 100.0 * Detected / covered;
        }
    }

    /// <summary><paramref name="count"/> as a percentage of <see cref="Total"/> (0 when there are none).</summary>
    public double PercentOfTotal(int count) => Total == 0 ? 0 : 100.0 * count / Total;

    /// <summary>Tallies a set of mutants. Parts of a report follow the rule of the whole.</summary>
    /// <param name="mutants">The mutants.</param>
    /// <param name="scoringRule">The rule for the scores.</param>
    public static MutationScore From(IEnumerable<Mutant> mutants, int scoringRule = StopsCount)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        Span<int> counts = stackalloc int[(int)MutantStatus.Unconfirmed + 1];
        foreach (Mutant mutant in mutants)
        {
            counts[(int)mutant.Status]++;
        }

        return new MutationScore(
            counts[(int)MutantStatus.Killed],
            counts[(int)MutantStatus.Survived],
            counts[(int)MutantStatus.Timeout],
            counts[(int)MutantStatus.HitLimit],
            counts[(int)MutantStatus.NoCoverage],
            counts[(int)MutantStatus.CompileError],
            counts[(int)MutantStatus.RuntimeError],
            counts[(int)MutantStatus.Ignored],
            counts[(int)MutantStatus.Pending],
            counts[(int)MutantStatus.Unconfirmed],
            scoringRule);
    }

    /// <summary>
    /// Adds up the counts of several reports. They need one rule: when one of them follows the old one, all do, since its stops were
    /// never confirmed.
    /// </summary>
    public static MutationScore Sum(IReadOnlyCollection<MutationScore> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        return new MutationScore(
            scores.Sum(s => s.Killed),
            scores.Sum(s => s.Survived),
            scores.Sum(s => s.Timeout),
            scores.Sum(s => s.HitLimit),
            scores.Sum(s => s.NoCoverage),
            scores.Sum(s => s.CompileError),
            scores.Sum(s => s.RuntimeError),
            scores.Sum(s => s.Ignored),
            scores.Sum(s => s.Pending),
            scores.Sum(s => s.Unconfirmed),
            scores.Count > 0 && scores.All(s => s.ScoringRule >= StopsCount) ? StopsCount : StopsLeftOut);
    }
}
