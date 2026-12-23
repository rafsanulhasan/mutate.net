namespace Bank.Application.Checking;

/// <summary>Interest and fees of the Checking product.</summary>
public sealed class CheckingCalculator
{
    public const decimal BaseRate = 0.0010m;
    public const decimal RateCap = 0.0050m;
    public const decimal MonthlyFee = 7.50m;
    public const decimal MinimumBalance = 500m;
    public const int FreeTransactions = 20;
    public const decimal PerTransactionFee = 0.10m;
    public const decimal FeeCap = 25.00m;

    public decimal AnnualRate(decimal balance, int tenureMonths)
    {
        decimal rate = BaseRate;
        if (balance >= 25000m)
        {
            rate += 0.0015m;
        }
        else if (balance >= 2500m)
        {
            rate += 0.0005m;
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
