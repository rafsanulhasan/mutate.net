namespace Bank.Application.Tests.Journeys;

/// <summary>What the scoring products and the lenders refuse once they know the customer.</summary>
public sealed class RiskJourneyTests(EmptyBankFixture bank) : IClassFixture<EmptyBankFixture>
{
    private async Task<Result<ProductContract>> OpenAsync(string code, Customer customer, decimal amount, int term = 0)
    {
        await using AsyncServiceScope scope = bank.Provider.CreateAsyncScope();
        return await Product.For(code, scope.ServiceProvider).OpenAsync(new ProductRequest(customer.Id, amount, term, "EUR"));
    }

    [Theory]
    [InlineData("PAY8", 10001)]
    [InlineData("FRA5", 5001)]
    [InlineData("FOR15", 20001)]
    [InlineData("COM10", 15001)]
    public async Task A_large_amount_from_a_new_customer_abroad_is_blocked(string code, int amount)
    {
        Customer customer = await bank.NewCustomerAsync(country: "BE");
        Result<ProductContract> opened = await OpenAsync(code, customer, amount);
        Assert.Equal([new Error("risk.blocked", "Blocked with a score of 80.")], opened.Errors);
    }

    [Theory]
    [InlineData("PAY8", 2501)]
    [InlineData("FRA5", 1001)]
    [InlineData("FOR15", 5001)]
    [InlineData("COM10", 3001)]
    public async Task A_medium_amount_from_a_new_customer_is_reviewed_unless_the_product_allows_more(string code, int amount)
    {
        Customer customer = await bank.NewCustomerAsync();
        Result<ProductContract> opened = await OpenAsync(code, customer, amount);
        Assert.Equal(code != "FOR15", opened.HasError("review.required"));
    }

    [Theory]
    [InlineData("MOR8", 60, "A payment of 217.76 is too high for the income.")]
    [InlineData("PER12", 60, "A payment of 234.23 is too high for the income.")]
    [InlineData("CAR7", 60, "A payment of 229.21 is too high for the income.")]
    [InlineData("CRE10", 36, "A payment of 415.40 is too high for the income.")]
    public async Task A_loan_must_fit_the_income(string code, int term, string expected)
    {
        Customer customer = await bank.NewCustomerAsync(income: 400m);
        Result<ProductContract> opened = await OpenAsync(code, customer, 12000m, term);
        Assert.Equal([new Error("loan.unaffordable", expected)], opened.Errors);
    }
}
