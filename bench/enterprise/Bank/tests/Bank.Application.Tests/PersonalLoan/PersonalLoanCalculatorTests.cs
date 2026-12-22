using System.Globalization;
using Bank.Application.PersonalLoan;

namespace Bank.Application.Tests.PersonalLoan;

public sealed class PersonalLoanCalculatorTests
{
    private readonly PersonalLoanCalculator _calculator = new();

    [Theory]
    [InlineData(RiskRating.Low, 12, "0.0690")]
    [InlineData(RiskRating.Medium, 61, "0.0890")]
    [InlineData(RiskRating.High, 60, "0.1090")]
    [InlineData(RiskRating.Prohibited, 72, "0.1540")]
    public void Apr_adds_risk_and_long_term_margins_within_bounds(RiskRating risk, int months, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Apr(risk, months));

    [Theory]
    [InlineData("10000", 12, "0.05", "856.07")]
    [InlineData("250000", 240, "0.04", "1514.95")]
    [InlineData("5000", 36, "0.12", "166.07")]
    public void Monthly_payment_amortizes_the_principal(string principal, int months, string rate, string expected)
    {
        decimal want = decimal.Parse(expected, CultureInfo.InvariantCulture);
        Assert.InRange(_calculator.MonthlyPayment(decimal.Parse(principal, CultureInfo.InvariantCulture), months, decimal.Parse(rate, CultureInfo.InvariantCulture)), want - 0.02m, want + 0.02m);
    }

    [Fact]
    public void Zero_rate_splits_the_principal_evenly() => Assert.Equal(100m, _calculator.MonthlyPayment(1200m, 12, 0m));

    [Fact]
    public void Nothing_to_pay_without_principal_or_term()
    {
        Assert.Equal(0m, _calculator.MonthlyPayment(0m, 12, 0.05m));
        Assert.Equal(0m, _calculator.MonthlyPayment(1000m, 0, 0.05m));
    }

    [Theory]
    [InlineData("100", "4000", true)]
    [InlineData("1000.01", "4000", false)]
    public void Affordability_compares_the_payment_with_income(string payment, string income, bool expected) =>
        Assert.Equal(expected, _calculator.IsAffordable(decimal.Parse(payment, CultureInfo.InvariantCulture), decimal.Parse(income, CultureInfo.InvariantCulture)));

    [Fact]
    public void Schedule_pays_off_the_loan()
    {
        IReadOnlyList<AmortizationLine> lines = _calculator.Schedule(6000m, 24, 0.06m);
        Assert.Equal(24, lines.Count);
        Assert.Equal(0m, lines[^1].Remaining);
        Assert.Equal(30m, lines[0].Interest);
        Assert.Equal(6000m, lines.Sum(l => l.Principal));
    }
}
