using Bank.Application.Savings;

namespace Bank.Application.Tests.Savings;

[Collection("Bank")]
public sealed class SavingsServiceTests(BankFixture fixture)
{
    private static ProductRequest Request(Guid customer, decimal amount = 2000m) => new(customer, amount, 0, "EUR");

    [Fact]
    public async Task Quote_for_an_eligible_customer_succeeds()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<SavingsQuote> quote = await fixture.Get<SavingsService>(scope).QuoteAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(quote.IsSuccess, string.Join(", ", quote.Errors.Select(e => e.Code)));
        Assert.Equal(2000m, quote.Value!.Amount);
        Assert.Equal(ProductTier.Bronze, quote.Value.Tier);
        Assert.False(quote.Value.ManualReview);
        Assert.Equal(0.0150m, quote.Value.Rate);
        Assert.Equal(2.50m, quote.Value.MonthlyAmount);
    }

    [Fact]
    public async Task Quote_for_an_unknown_customer_fails()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<SavingsQuote> quote = await fixture.Get<SavingsService>(scope).QuoteAsync(Request(Guid.NewGuid()), BankFixture.Token);
        Assert.True(quote.HasError("customer.notFound"));
    }

    [Fact]
    public async Task Quote_for_a_customer_outside_the_markets_is_refused()
    {
        Customer customer = await fixture.NewCustomerAsync(country: "PT");
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<SavingsQuote> quote = await fixture.Get<SavingsService>(scope).QuoteAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(quote.HasError("customer.notEligible"));
    }

    [Fact]
    public async Task An_invalid_request_is_refused()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<SavingsQuote> quote = await fixture.Get<SavingsService>(scope).QuoteAsync(Request(Guid.NewGuid(), 0m), BankFixture.Token);
        Assert.True(quote.HasError("amount.positive"));
        Assert.False(quote.HasError("customer.notFound"));
    }

    [Fact]
    public async Task Open_books_the_contract_and_notifies()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<ProductContract> opened = await fixture.Get<SavingsService>(scope).OpenAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        ProductContract contract = opened.Value!;
        Assert.Equal("SAV7", contract.Product);
        Assert.Equal(new DateOnly(2026, 6, 15), contract.StartsOn);
        Account? account = await fixture.Get<IAccountRepository>(scope).GetAsync(contract.AccountId, BankFixture.Token);
        Assert.Equal(2000m, account!.Balance);
        Assert.Contains(fixture.Notifications.Sent, n => n.Customer == customer.Id && n.Template == "SAV7.opened");
        IReadOnlyList<ProductContract> held = await fixture.Provider.GetServices<IContractRepository>().Single(s => s.Product == "SAV7").ByCustomerAsync(customer.Id, BankFixture.Token);
        Assert.Single(held);
    }
}

public sealed class SavingsMonthEndTests(SlowBankFixture fixture) : IClassFixture<SlowBankFixture>
{
    [Fact]
    public async Task Month_end_books_interest_and_fees_for_open_contracts()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        SavingsService service = fixture.Get<SavingsService>(scope);
        Result<ProductContract> opened = await service.OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"), BankFixture.Token);
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        MonthEndResult result = await service.ApplyMonthEndAsync(new DateOnly(2026, 6, 30), BankFixture.Token);
        Assert.Equal(1, result.Contracts);
        Assert.Equal(2.50m, result.Credited);
        Assert.Equal(0.00m, result.Charged);
    }
}

public sealed class SavingsFeeTests(SlowBankFixture fixture) : IClassFixture<SlowBankFixture>
{
    [Theory]
    [InlineData(1999, 1)]
    [InlineData(2000, 0)]
    public async Task A_fee_takes_no_more_than_is_available(int withdrawn, int booked)
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        SavingsService service = fixture.Get<SavingsService>(scope);
        ProductContract contract = (await service.OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"), BankFixture.Token)).Value!;
        await fixture.Get<Accounts.AccountService>(scope).WithdrawAsync(contract.AccountId, withdrawn, "cash", BankFixture.Token);
        MonthEndResult result = await service.ApplyMonthEndAsync(new DateOnly(2026, 6, 30), BankFixture.Token);
        Account? account = await fixture.Get<IAccountRepository>(scope).GetAsync(contract.AccountId, BankFixture.Token);
        Assert.Equal(0m, account!.Balance);
        IReadOnlyList<LedgerEntry> entries = await fixture.Get<ILedger>(scope).ForAccountAsync(contract.AccountId, BankFixture.Token);
        Assert.Equal(0m, entries.Sum(e => e.SignedAmount));
        Assert.Equal(booked, result.Charged);
    }
}
