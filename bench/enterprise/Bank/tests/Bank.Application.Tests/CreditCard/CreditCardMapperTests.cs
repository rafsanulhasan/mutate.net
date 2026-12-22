using Bank.Application.CreditCard;

namespace Bank.Application.Tests.CreditCard;

public sealed class CreditCardMapperTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static ProductContract Contract(int term, DateOnly start, decimal amount = 1234.5m) =>
        new(Guid.Parse("0123456789abcdef0123456789abcdef"), Guid.NewGuid(), Guid.NewGuid(), "CRE10", amount, term, 0.0425m, ProductTier.Silver, start);

    [Theory]
    [InlineData(0, "open-ended")]
    [InlineData(30, "2 years 6 months")]
    public void Term_is_written_out(int term, string expected) =>
        Assert.Equal(expected, CreditCardMapper.ToView(Contract(term, Today), Today).Term);

    [Fact]
    public void View_shows_reference_amount_and_status()
    {
        CreditCardView view = CreditCardMapper.ToView(Contract(12, Today.AddMonths(-13)), Today);
        Assert.Equal("CRE10-01234567", view.Reference);
        Assert.Equal("1,234.50", view.Amount);
        Assert.Equal("silver", view.Tier);
        Assert.Equal("ended", view.Status);
        Assert.Equal("pending", CreditCardMapper.ToView(Contract(12, Today.AddDays(1)), Today).Status);
        Assert.Equal(new[] { "2,000.00", "1,234.50" }, CreditCardMapper.ToViews([Contract(0, Today), Contract(0, Today, 2000m)], Today).Select(v => v.Amount));
    }
}
