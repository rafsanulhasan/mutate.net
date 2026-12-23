namespace Bank.Application.Rewards;

/// <summary>Interest and fees of the Rewards product.</summary>
public sealed class RewardsCalculator
{
    public const decimal BaseRate = 0.0050m;
    public const decimal RateCap = 0.0100m;
    public const decimal MonthlyFee = 2.00m;
    public const decimal MinimumBalance = 250m;
    public const int FreeTransactions = 10;
    public const decimal PerTransactionFee = 0.05m;
    public const decimal FeeCap = 6.00m;

    public decimal AnnualRate(decimal balance, int tenureMonths)
    {
        decimal rate = BaseRate;
        if (balance >= 10000m)
        {
            rate += 0.0035m;
        }
        else if (balance >= 1000m)
        {
            rate += 0.0020m;
        }

        if (tenureMonths > 24)
        {
            rate += 0.0025m;
        }

        return Math.Min(rate, RateCap);
    }

    public decimal MonthlyInterest(decimal balance, int tenureMonths)
    {
        if (balance <= 0m)
        {
            return 0m;
        }

        return Math.Round(balance * AnnualRate(balance, tenureMonths) / 12m, 2);
    }

    public decimal Fee(decimal balance, int transactions)
    {
        decimal fee = balance < MinimumBalance ? MonthlyFee : 0m;
        int extra = Math.Max(0, transactions - FreeTransactions);
        fee += extra * PerTransactionFee;
        return Math.Min(fee, FeeCap);
    }

    public decimal Project(decimal balance, int months, int tenureMonths)
    {
        decimal projected = balance;
        for (int month = 0; month < months; month++)
        {
            projected += MonthlyInterest(projected, tenureMonths + month) - Fee(projected, 0);
        }

        return Math.Round(projected, 2);
    }

    public IReadOnlyList<decimal> InterestSchedule(decimal balance, int months, int tenureMonths) =>
        Enumerable.Range(0, months).Select(m => MonthlyInterest(balance, tenureMonths + m)).ToList();
}
