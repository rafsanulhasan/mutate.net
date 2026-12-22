using Bank.Application.TermDeposit;

namespace Bank.Application.Tests.TermDeposit;

public sealed class TermDepositValidatorTests
{
    private readonly TermDepositValidator _validator = new();

    [Fact]
    public void A_complete_request_is_valid() =>
        Assert.Empty(_validator.Validate(new ProductRequest(Guid.NewGuid(), 2000m, 12, "EUR")));

    [Theory]
    [InlineData("0", 12, "EUR", "amount.positive")]
    [InlineData("2000001", 12, "EUR", "amount.max")]
    [InlineData("100", 121, "EUR", "term.range")]
    [InlineData("100", 12, "XYZ", "currency.unsupported")]
    public void A_broken_rule_is_reported_by_code(string amount, int term, string currency, string code)
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.NewGuid(), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), term, currency));
        Assert.Equal(code, Assert.Single(errors).Code);
    }

    [Fact]
    public void Missing_customer_and_long_purpose_are_both_reported()
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.Empty, 2000m, 12, "EUR", new string('x', 201)));
        Assert.Equal(new[] { "customer.required", "purpose.length" }, errors.Select(e => e.Code));
    }
}
