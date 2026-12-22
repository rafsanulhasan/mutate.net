using System.Globalization;
using Bank.Application.Checking;

namespace Bank.Application.Tests.Checking;

public sealed class CheckingCalculatorTests
{
    private readonly CheckingCalculator _calculator = new();

    [Theory]
    [InlineData("2499", 0, "0.0010")]
    [InlineData("2500", 12, "0.0015")]
    [InlineData("25000", 30, "0.0050")]
    [InlineData("50000", 36, "0.0050")]
    public void Annual_rate_follows_the_balance_tiers(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.AnnualRate(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("0", 0, "0")]
    [InlineData("3000", 0, "0.38")]
    [InlineData("26000", 30, "10.83")]
    public void Monthly_interest_is_rounded_to_cents(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.MonthlyInterest(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("499", 23, "7.80")]
    [InlineData("500", 20, "0.00")]
    [InlineData("510", 1020, "25.00")]
    public void Fee_charges_low_balances_and_extra_transactions_up_to_the_cap(string balance, int transactions, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(balance, CultureInfo.InvariantCulture), transactions));

    [Fact]
    public void Projection_compounds_interest_less_fees() =>
        Assert.Equal(2503.72m, _calculator.Project(2500m, 12, 0));

    [Fact]
    public void Interest_schedule_has_a_line_per_month()
    {
        IReadOnlyList<decimal> schedule = _calculator.InterestSchedule(25000m, 3, 23);
        Assert.Equal(3, schedule.Count);
        Assert.Equal(5.21m, schedule[0]);
        Assert.True(schedule[2] >= schedule[0]);
    }
}
