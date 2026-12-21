namespace MutateNet.Core;

/// <summary>Counts per outcome and the scores derived from them.</summary>
public readonly record struct MutationScore(
    int Total,
    int Killed,
    int Survived,
    int Timeout,
    int NoCoverage,
    int CompileError,
    int RuntimeError,
    int Ignored,
    int Pending)
{
    /// <summary>Detected over all valid mutants (killed + timeout over killed + timeout + survived + no coverage), as a percentage; null when there are none.</summary>
    public double? Score
    {
        get
        {
            int valid = Killed + Timeout + Survived + NoCoverage;
            return valid == 0 ? null : 100.0 * (Killed + Timeout) / valid;
        }
    }

    /// <summary>Detected over covered mutants only, as a percentage; null when none are covered.</summary>
    public double? CoveredScore
    {
        get
        {
            int covered = Killed + Timeout + Survived;
            return covered == 0 ? null : 100.0 * (Killed + Timeout) / covered;
        }
    }

    /// <summary><paramref name="count"/> as a percentage of all mutants (0 when there are none).</summary>
    public double PercentOfTotal(int count) => Total == 0 ? 0 : 100.0 * count / Total;

    /// <summary>Tallies a set of mutants.</summary>
    public static MutationScore From(IEnumerable<Mutant> mutants)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        Span<int> counts = stackalloc int[(int)MutantStatus.Ignored + 1];
        int total = 0;
        foreach (Mutant mutant in mutants)
        {
            counts[(int)mutant.Status]++;
            total++;
        }

        return new MutationScore(
            total,
            counts[(int)MutantStatus.Killed],
            counts[(int)MutantStatus.Survived],
            counts[(int)MutantStatus.Timeout],
            counts[(int)MutantStatus.NoCoverage],
            counts[(int)MutantStatus.CompileError],
            counts[(int)MutantStatus.RuntimeError],
            counts[(int)MutantStatus.Ignored],
            counts[(int)MutantStatus.Pending]);
    }
}
