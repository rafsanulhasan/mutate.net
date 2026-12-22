namespace Bank.Application.Compliance;

/// <summary>Risk scoring and charges of the Compliance product.</summary>
public sealed class ComplianceCalculator
{
    public const decimal HighAmount = 15000m;
    public const decimal MediumAmount = 3000m;
    public const int ReviewAt = 30;
    public const int BlockAt = 60;
    public const decimal FeeRate = 0.0010m;
    public const decimal MinimumFee = 0.00m;
    public const decimal MaximumFee = 10.00m;
    public const decimal InternationalSurcharge = 1.00m;

    public int Score(RiskSignals signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        int score = 0;
        if (signals.Amount > HighAmount)
        {
            score += 30;
        }
        else if (signals.Amount > MediumAmount)
        {
            score += 15;
        }

        if (signals.CountryMismatch)
        {
            score += 25;
        }

        if (signals.NewDevice)
        {
            score += 10;
        }

        score += Math.Min(signals.RecentAttempts * 5, 20);
        if (signals.AccountAgeDays < 30)
        {
            score += 15;
        }

        return Math.Clamp(score, 0, 100);
    }

    public Decision Decide(int score) =>
        score >= BlockAt ? Decision.Block
        : score >= ReviewAt ? Decision.Review
        : Decision.Approve;

    public decimal Fee(decimal amount, bool international)
    {
        decimal fee = Math.Max(MinimumFee, Math.Round(amount * FeeRate, 2));
        if (international)
        {
            fee += InternationalSurcharge;
        }

        return Math.Min(fee, MaximumFee);
    }

    public IReadOnlyDictionary<Decision, int> Summarize(IEnumerable<RiskSignals> batch) =>
        batch.Select(s => Decide(Score(s)))
            .GroupBy(d => d)
            .ToDictionary(g => g.Key, g => g.Count());
}
