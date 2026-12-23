using Bank.Application.ForeignExchange;

namespace Bank.Application.Tests.ForeignExchange;

public sealed class ForeignExchangeValidatorTests
{
    private readonly ForeignExchangeValidator _validator = new();

    [Fact]
    public void A_complete_request_is_valid() =>
        Assert.Empty(_validator.Validate(new ProductRequest(Guid.NewGuid(), 500m, 0, "EUR")));

    [Theory]
    [InlineData("0", 0, "EUR", "amount.positive")]
    [InlineData("1000001", 0, "EUR", "amount.max")]
    [InlineData("100", 1, "EUR", "term.range")]
    [InlineData("100", 0, "XYZ", "currency.unsupported")]
    public void A_broken_rule_is_reported_by_code(string amount, int term, string currency, string code)
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.NewGuid(), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), term, currency));
        Assert.Equal(code, Assert.Single(errors).Code);
    }

    [Fact]
    public void Missing_customer_and_long_purpose_are_both_reported()
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.Empty, 500m, 0, "EUR", new string('x', 201)));
        Assert.Equal(new[] { "customer.required", "purpose.length" }, errors.Select(e => e.Code));
    }
}
