using System.Globalization;
using Bank.Application.Rewards;

namespace Bank.Application.Tests.Rewards;

public sealed class RewardsCalculatorTests
{
    private readonly RewardsCalculator _calculator = new();

    [Theory]
    [InlineData("999", 0, "0.0050")]
    [InlineData("1000", 12, "0.0070")]
    [InlineData("10000", 30, "0.0100")]
    [InlineData("20000", 36, "0.0100")]
    public void Annual_rate_follows_the_balance_tiers(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.AnnualRate(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("0", 0, "0")]
    [InlineData("1500", 0, "0.88")]
    [InlineData("11000", 30, "9.17")]
    public void Monthly_interest_is_rounded_to_cents(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.MonthlyInterest(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
    [InlineData("249", 13, "2.15")]
    [InlineData("250", 10, "0.00")]
    [InlineData("260", 1010, "6.00")]
    public void Fee_charges_low_balances_and_extra_transactions_up_to_the_cap(string balance, int transactions, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(balance, CultureInfo.InvariantCulture), transactions));

    [Fact]
    public void Projection_compounds_interest_less_fees() =>
        Assert.Equal(1007.03m, _calculator.Project(1000m, 12, 0));

    [Fact]
    public void Interest_schedule_has_a_line_per_month()
    {
        IReadOnlyList<decimal> schedule = _calculator.InterestSchedule(10000m, 3, 23);
        Assert.Equal(3, schedule.Count);
        Assert.Equal(7.08m, schedule[0]);
        Assert.True(schedule[2] >= schedule[0]);
    }
}
