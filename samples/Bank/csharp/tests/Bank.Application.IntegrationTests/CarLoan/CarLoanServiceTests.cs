using Bank.Application.CarLoan;

namespace Bank.Application.Tests.CarLoan;

[Collection("Bank")]
public sealed class CarLoanServiceTests(BankFixture fixture)
{
    private static ProductRequest Request(Guid customer, decimal amount = 2000m) => new(customer, amount, 36, "EUR");

    [Fact]
    public async Task Quote_for_an_eligible_customer_succeeds()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<CarLoanQuote> quote = await fixture.Get<CarLoanService>(scope).QuoteAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(quote.IsSuccess, string.Join(", ", quote.Errors.Select(e => e.Code)));
        Assert.Equal(2000m, quote.Value!.Amount);
        Assert.Equal(ProductTier.Bronze, quote.Value.Tier);
        Assert.False(quote.Value.ManualReview);
        Assert.Equal(0.0550m, quote.Value.Rate);
        Assert.InRange(quote.Value.MonthlyAmount, 60.37m, 60.41m);
    }

    [Fact]
    public async Task Quote_for_an_unknown_customer_fails()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<CarLoanQuote> quote = await fixture.Get<CarLoanService>(scope).QuoteAsync(Request(Guid.NewGuid()), BankFixture.Token);
        Assert.True(quote.HasError("customer.notFound"));
    }

    [Fact]
    public async Task Quote_for_a_customer_outside_the_markets_is_refused()
    {
        Customer customer = await fixture.NewCustomerAsync(country: "PT");
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<CarLoanQuote> quote = await fixture.Get<CarLoanService>(scope).QuoteAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(quote.HasError("customer.notEligible"));
    }

    [Fact]
    public async Task An_invalid_request_is_refused()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<CarLoanQuote> quote = await fixture.Get<CarLoanService>(scope).QuoteAsync(Request(Guid.NewGuid(), 0m), BankFixture.Token);
        Assert.True(quote.HasError("amount.positive"));
        Assert.False(quote.HasError("customer.notFound"));
    }

    [Fact]
    public async Task Open_books_the_contract_and_notifies()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<ProductContract> opened = await fixture.Get<CarLoanService>(scope).OpenAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        ProductContract contract = opened.Value!;
        Assert.Equal("CAR7", contract.Product);
        Assert.Equal(new DateOnly(2026, 6, 15), contract.StartsOn);
        Account? account = await fixture.Get<IAccountRepository>(scope).GetAsync(contract.AccountId, BankFixture.Token);
        Assert.Equal(-2000m, account!.Balance);
        Assert.Contains(fixture.Notifications.Sent, n => n.Customer == customer.Id && n.Template == "CAR7.opened");
        IReadOnlyList<ProductContract> held = await fixture.Provider.GetServices<IContractRepository>().Single(s => s.Product == "CAR7").ByCustomerAsync(customer.Id, BankFixture.Token);
        Assert.Single(held);
    }
}

public sealed class CarLoanMonthEndTests(SlowBankFixture fixture) : IClassFixture<SlowBankFixture>
{
    [Fact]
    public async Task Month_end_books_interest_and_fees_for_open_contracts()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        CarLoanService service = fixture.Get<CarLoanService>(scope);
        Result<ProductContract> opened = await service.OpenAsync(new ProductRequest(customer.Id, 2000m, 36, "EUR"), BankFixture.Token);
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        MonthEndResult result = await service.ApplyMonthEndAsync(new DateOnly(2026, 6, 30), BankFixture.Token);
        Assert.Equal(1, result.Contracts);
        Assert.InRange(result.Credited, 60.37m, 60.41m);
        Assert.True(result.Charged > 0m);
    }
}
