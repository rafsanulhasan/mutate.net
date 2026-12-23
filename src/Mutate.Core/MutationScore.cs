namespace MutateNet.Core;

/// <summary>
/// Counts per outcome and the scores derived from them. The mutants that count are the ones the tests killed or did not
/// kill; timeouts, hit limits, compile errors, runtime errors and ignored mutants say nothing about that, so they are
/// counted on their own and are in neither the total nor the score.
/// </summary>
public readonly record struct MutationScore(
    int Killed,
    int Survived,
    int Timeout,
    int HitLimit,
    int NoCoverage,
    int CompileError,
    int RuntimeError,
    int Ignored,
    int Pending)
{
    /// <summary>The mutants that count: killed, survived, without coverage, and still to be tested.</summary>
    public int Total => Killed + Survived + NoCoverage + Pending;

    /// <summary>The rest: timeouts, hit limits, compile errors, runtime errors and ignored mutants.</summary>
    public int NotCounted => Timeout + HitLimit + CompileError + RuntimeError + Ignored;

    /// <summary>Killed over killed, survived and without coverage, as a percentage; null when there are none.</summary>
    public double? Score
    {
        get
        {
            int tested = Killed + Survived + NoCoverage;
            return tested == 0 ? null : 100.0 * Killed / tested;
        }
    }

    /// <summary>Killed over killed and survived, as a percentage; null when no test reaches a mutant.</summary>
    public double? CoveredScore
    {
        get
        {
            int covered = Killed + Survived;
            return covered == 0 ? null : 100.0 * Killed / covered;
        }
    }

    /// <summary><paramref name="count"/> as a percentage of <see cref="Total"/> (0 when there are none).</summary>
    public double PercentOfTotal(int count) => Total == 0 ? 0 : 100.0 * count / Total;

    /// <summary>Tallies a set of mutants.</summary>
    public static MutationScore From(IEnumerable<Mutant> mutants)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        Span<int> counts = stackalloc int[(int)MutantStatus.Ignored + 1];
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
            counts[(int)MutantStatus.Pending]);
    }
}
