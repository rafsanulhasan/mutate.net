using Bank.Application.CreditCard;

namespace Bank.Application.Tests.CreditCard;

public sealed class CreditCardValidatorTests
{
    private readonly CreditCardValidator _validator = new();

    [Fact]
    public void A_complete_request_is_valid() =>
        Assert.Empty(_validator.Validate(new ProductRequest(Guid.NewGuid(), 2000m, 36, "EUR")));

    [Theory]
    [InlineData("0", 36, "EUR", "amount.positive")]
    [InlineData("25001", 36, "EUR", "amount.max")]
    [InlineData("100", 37, "EUR", "term.range")]
    [InlineData("100", 36, "XYZ", "currency.unsupported")]
    public void A_broken_rule_is_reported_by_code(string amount, int term, string currency, string code)
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.NewGuid(), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), term, currency));
        Assert.Equal(code, Assert.Single(errors).Code);
    }

    [Fact]
    public void Missing_customer_and_long_purpose_are_both_reported()
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.Empty, 2000m, 36, "EUR", new string('x', 201)));
        Assert.Equal(new[] { "customer.required", "purpose.length" }, errors.Select(e => e.Code));
    }
}
