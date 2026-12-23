namespace Bank.Application.PersonalLoan;

public sealed record AmortizationLine(int Month, decimal Payment, decimal Interest, decimal Principal, decimal Remaining);

/// <summary>Pricing and affordability of the PersonalLoan product.</summary>
public sealed class PersonalLoanCalculator
{
    public const decimal BaseApr = 0.0690m;
    public const decimal MinApr = 0.0450m;
    public const decimal MaxApr = 0.1600m;
    public const int LongTermMonths = 60;
    public const decimal MaxDebtRatio = 0.25m;

    public decimal Apr(Bank.Domain.RiskRating risk, int months)
    {
        decimal apr = BaseApr + risk switch
        {
            Bank.Domain.RiskRating.Low => 0m,
            Bank.Domain.RiskRating.Medium => 0.015m,
            Bank.Domain.RiskRating.High => 0.04m,
            _ => 0.08m,
        };
        if (months > LongTermMonths)
        {
            apr += 0.005m;
        }

        return Math.Clamp(apr, MinApr, MaxApr);
    }

    public decimal MonthlyPayment(decimal principal, int months, decimal annualRate)
    {
        if (principal <= 0m || months <= 0)
        {
            return 0m;
        }

        if (annualRate == 0m)
        {
            return Math.Round(principal / months, 2);
        }

        decimal r = annualRate / 12m;
        decimal factor = 1m;
        for (int i = 0; i < months; i++)
        {
            factor *= 1m + r;
        }

        return Math.Round(principal * r * factor / (factor - 1m), 2);
    }

    public decimal TotalInterest(decimal principal, int months, decimal annualRate) =>
        (MonthlyPayment(principal, months, annualRate) * months) - principal;

    public bool IsAffordable(decimal payment, decimal monthlyIncome) =>
        monthlyIncome > 0m && payment / monthlyIncome <= MaxDebtRatio;

    public IReadOnlyList<AmortizationLine> Schedule(decimal principal, int months, decimal annualRate)
    {
        var lines = new List<AmortizationLine>(months);
        decimal payment = MonthlyPayment(principal, months, annualRate);
        decimal remaining = principal;
        for (int month = 1; month <= months; month++)
        {
            decimal interest = Math.Round(remaining * annualRate / 12m, 2);
            decimal part = month == months ? remaining : payment - interest;
            remaining -= part;
            lines.Add(new AmortizationLine(month, part + interest, interest, part, remaining));
        }

        return lines;
    }
}
