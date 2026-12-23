namespace Bank.Application.Payments;

/// <summary>Risk scoring and charges of the Payments product.</summary>
public sealed class PaymentsCalculator
{
    public const decimal HighAmount = 10000m;
    public const decimal MediumAmount = 2500m;
    public const int ReviewAt = 40;
    public const int BlockAt = 70;
    public const decimal FeeRate = 0.0015m;
    public const decimal MinimumFee = 0.50m;
    public const decimal MaximumFee = 25.00m;
    public const decimal InternationalSurcharge = 2.50m;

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
