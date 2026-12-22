using System.Globalization;
using Bank.Application.Savings;

namespace Bank.Application.Tests.Savings;

public sealed class SavingsCalculatorTests
{
    private readonly SavingsCalculator _calculator = new();

    [Theory]
    [InlineData("4999", 0, "0.0150")]
    [InlineData("5000", 12, "0.0190")]
    [InlineData("50000", 30, "0.0265")]
    [InlineData("100000", 36, "0.0265")]
    public void Annual_rate_follows_the_balance_tiers(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.AnnualRate(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("0", 0, "0")]
    [InlineData("5500", 0, "8.71")]
    [InlineData("51000", 30, "112.62")]
    public void Monthly_interest_is_rounded_to_cents(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.MonthlyInterest(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("999", 8, "4.75")]
    [InlineData("1000", 5, "0.00")]
    [InlineData("1010", 1005, "15.00")]
    public void Fee_charges_low_balances_and_extra_transactions_up_to_the_cap(string balance, int transactions, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(balance, CultureInfo.InvariantCulture), transactions));

    [Fact]
    public void Projection_compounds_interest_less_fees() =>
        Assert.Equal(5095.83m, _calculator.Project(5000m, 12, 0));

    [Fact]
    public void Interest_schedule_has_a_line_per_month()
    {
        IReadOnlyList<decimal> schedule = _calculator.InterestSchedule(50000m, 3, 23);
        Assert.Equal(3, schedule.Count);
        Assert.Equal(100.00m, schedule[0]);
        Assert.True(schedule[2] >= schedule[0]);
    }
}
