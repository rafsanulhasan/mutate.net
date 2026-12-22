using Bank.Application.Mortgage;

namespace Bank.Application.Tests.Mortgage;

public sealed class MortgageValidatorTests
{
    private readonly MortgageValidator _validator = new();

    [Fact]
    public void A_complete_request_is_valid() =>
        Assert.Empty(_validator.Validate(new ProductRequest(Guid.NewGuid(), 2000m, 60, "EUR")));

    [Theory]
    [InlineData("0", 60, "EUR", "amount.positive")]
    [InlineData("1500001", 60, "EUR", "amount.max")]
    [InlineData("100", 361, "EUR", "term.range")]
    [InlineData("100", 60, "XYZ", "currency.unsupported")]
    public void A_broken_rule_is_reported_by_code(string amount, int term, string currency, string code)
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.NewGuid(), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), term, currency));
        Assert.Equal(code, Assert.Single(errors).Code);
    }

    [Fact]
    public void Missing_customer_and_long_purpose_are_both_reported()
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.Empty, 2000m, 60, "EUR", new string('x', 201)));
        Assert.Equal(new[] { "customer.required", "purpose.length" }, errors.Select(e => e.Code));
    }
}
