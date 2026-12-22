using System.Globalization;
using Bank.Application.ForeignExchange;

namespace Bank.Application.Tests.ForeignExchange;

public sealed class ForeignExchangeCalculatorTests
{
    private readonly ForeignExchangeCalculator _calculator = new();

    [Theory]
    [InlineData("100", false, false, 0, 400, 0)]
    [InlineData("5001", true, false, 1, 400, 45)]
    [InlineData("20001", true, true, 2, 10, 90)]
    [InlineData("20001", true, true, 9, 1, 100)]
    [InlineData("5000", false, true, 0, 30, 10)]
    public void Score_weighs_the_signals(string amount, bool mismatch, bool newDevice, int attempts, int ageDays, int expected) =>
        Assert.Equal(expected, _calculator.Score(new RiskSignals(decimal.Parse(amount, CultureInfo.InvariantCulture), mismatch, newDevice, attempts, ageDays)));

    [Theory]
    [InlineData(80, Decision.Block)]
    [InlineData(45, Decision.Review)]
    [InlineData(44, Decision.Approve)]
    public void Decision_follows_the_thresholds(int score, Decision expected) => Assert.Equal(expected, _calculator.Decide(score));

    [Theory]
    [InlineData("100", false, "1.00")]
    [InlineData("100000", true, "75.00")]
    [InlineData("5000", false, "20.00")]
    public void Fee_has_a_floor_a_cap_and_a_surcharge(string amount, bool international, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(amount, CultureInfo.InvariantCulture), international));

    [Fact]
    public void Summary_counts_decisions()
    {
        IReadOnlyDictionary<Decision, int> summary = _calculator.Summarize(
        [
            new RiskSignals(1m, false, false, 0, 400),
            new RiskSignals(1m, false, false, 0, 400),
            new RiskSignals(20000m + 1m, true, true, 9, 1),
        ]);
        Assert.Equal(2, summary[Decision.Approve]);
        Assert.Equal(1, summary[Decision.Block]);
        Assert.False(summary.ContainsKey(Decision.Review));
    }
}
