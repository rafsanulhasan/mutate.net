using System.Globalization;
using Bank.Application.TermDeposit;

namespace Bank.Application.Tests.TermDeposit;

public sealed class TermDepositCalculatorTests
{
    private readonly TermDepositCalculator _calculator = new();

    [Theory]
    [InlineData("9999", 0, "0.0250")]
    [InlineData("10000", 12, "0.0275")]
    [InlineData("100000", 30, "0.0325")]
    [InlineData("200000", 36, "0.0325")]
    public void Annual_rate_follows_the_balance_tiers(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.AnnualRate(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("0", 0, "0")]
    [InlineData("10500", 0, "24.06")]
    [InlineData("101000", 30, "273.54")]
    public void Monthly_interest_is_rounded_to_cents(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.MonthlyInterest(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("-1", 3, "15.00")]
    [InlineData("0", 0, "0.00")]
    [InlineData("10", 1000, "50.00")]
    public void Fee_charges_low_balances_and_extra_transactions_up_to_the_cap(string balance, int transactions, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(balance, CultureInfo.InvariantCulture), transactions));

    [Fact]
    public void Projection_compounds_interest_less_fees() =>
        Assert.Equal(10278.49m, _calculator.Project(10000m, 12, 0));

    [Fact]
    public void Interest_schedule_has_a_line_per_month()
    {
        IReadOnlyList<decimal> schedule = _calculator.InterestSchedule(100000m, 3, 23);
        Assert.Equal(3, schedule.Count);
        Assert.Equal(250.00m, schedule[0]);
        Assert.True(schedule[2] >= schedule[0]);
    }
}
