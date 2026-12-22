namespace Bank.Application.Savings;

/// <summary>Interest and fees of the Savings product.</summary>
public sealed class SavingsCalculator
{
    public const decimal BaseRate = 0.0150m;
    public const decimal RateCap = 0.0300m;
    public const decimal MonthlyFee = 4.00m;
    public const decimal MinimumBalance = 1000m;
    public const int FreeTransactions = 5;
    public const decimal PerTransactionFee = 0.25m;
    public const decimal FeeCap = 15.00m;

    public decimal AnnualRate(decimal balance, int tenureMonths)
    {
        decimal rate = BaseRate;
        if (balance >= 50000m)
        {
            rate += 0.0090m;
        }
        else if (balance >= 5000m)
        {
            rate += 0.0040m;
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
