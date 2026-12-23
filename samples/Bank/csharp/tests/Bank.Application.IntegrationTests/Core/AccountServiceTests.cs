using Bank.Application.Accounts;

namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class AccountServiceTests(BankFixture fixture)
{
    private async Task<(AsyncServiceScope Scope, AccountService Service, Account Account)> OpenAsync(decimal deposit = 0m, decimal overdraft = 0m)
    {
        Customer customer = await fixture.NewCustomerAsync();
        AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        Result<Account> opened = await service.OpenAsync(customer.Id, "CUR", "EUR", overdraft, BankFixture.Token);
        Assert.True(opened.IsSuccess);
        if (deposit > 0m)
        {
            Assert.True((await service.DepositAsync(opened.Value!.Id, deposit, "salary", BankFixture.Token)).IsSuccess);
        }

        return (scope, service, opened.Value!);
    }

    [Fact]
    public async Task Open_refuses_unknown_customers_and_currencies()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        Assert.True((await service.OpenAsync(Guid.NewGuid(), "CUR", "EUR", 0m, BankFixture.Token)).HasError("customer.notFound"));
        Assert.True((await service.OpenAsync(customer.Id, "CUR", "XYZ", 0m, BankFixture.Token)).HasError("currency.unsupported"));
    }

    [Fact]
    public async Task High_risk_customers_get_no_overdraft()
    {
        Customer customer = await fixture.NewCustomerAsync(country: "PT", segment: Segment.Business, income: 0m);
        Assert.Equal(RiskRating.High, customer.Risk);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<AccountService>(scope).OpenAsync(customer.Id, "CUR", "EUR", 500m, BankFixture.Token)).HasError("overdraft.notAllowed"));
    }

    [Fact]
    public async Task A_customer_holds_at_most_ten_open_accounts()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        for (int i = 0; i < 10; i++)
        {
            Assert.True((await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).IsSuccess);
        }

        Assert.True((await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).HasError("account.tooMany"));
    }

    [Fact]
    public async Task Deposit_and_withdraw_move_the_balance()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 1000m);
        await using (scope)
        {
            Result<decimal> after = await service.WithdrawAsync(account.Id, 250m, "rent", BankFixture.Token);
            Assert.Equal(750m, after.Value);
            Assert.Equal(750m, account.Balance);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Amounts_must_be_positive(string amount)
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync();
        await using (scope)
        {
            decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
            Assert.True((await service.DepositAsync(account.Id, value, "x", BankFixture.Token)).HasError("amount.positive"));
            Assert.True((await service.WithdrawAsync(account.Id, value, "x", BankFixture.Token)).HasError("amount.positive"));
        }
    }

    [Fact]
    public async Task Withdrawals_respect_the_daily_limit()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 9000m);
        await using (scope)
        {
            Assert.True((await service.WithdrawAsync(account.Id, 3000m, "a", BankFixture.Token)).IsSuccess);
            Assert.True((await service.WithdrawAsync(account.Id, 2000m, "b", BankFixture.Token)).IsSuccess);
            Assert.True((await service.WithdrawAsync(account.Id, 0.01m, "c", BankFixture.Token)).HasError("limit.daily"));
        }
    }

    [Fact]
    public async Task Withdrawals_cannot_exceed_balance_and_overdraft()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 100m, overdraft: 50m);
        await using (scope)
        {
            Assert.True((await service.WithdrawAsync(account.Id, 150.01m, "x", BankFixture.Token)).HasError("funds.insufficient"));
            Assert.Equal(-50m, (await service.WithdrawAsync(account.Id, 150m, "x", BankFixture.Token)).Value);
        }
    }

    [Fact]
    public async Task Frozen_accounts_take_no_bookings()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 100m);
        await using (scope)
        {
            account.Freeze();
            Assert.True((await service.DepositAsync(account.Id, 1m, "x", BankFixture.Token)).HasError("account.notOpen"));
            Assert.True((await service.WithdrawAsync(account.Id, 1m, "x", BankFixture.Token)).HasError("account.notOpen"));
            account.Unfreeze();
            Assert.True((await service.DepositAsync(account.Id, 1m, "x", BankFixture.Token)).IsSuccess);
        }
    }

    [Fact]
    public async Task Only_empty_accounts_close()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 10m);
        await using (scope)
        {
            Assert.True((await service.CloseAsync(account.Id, BankFixture.Token)).HasError("account.notEmpty"));
            await service.WithdrawAsync(account.Id, 10m, "x", BankFixture.Token);
            Assert.True((await service.CloseAsync(account.Id, BankFixture.Token)).IsSuccess);
            Assert.Equal(AccountStatus.Closed, account.Status);
            Assert.True((await service.CloseAsync(Guid.NewGuid(), BankFixture.Token)).HasError("account.notFound"));
        }
    }

    [Fact]
    public async Task Summaries_list_open_accounts_by_product_then_balance()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        Account a = (await service.OpenAsync(customer.Id, "SAV", "EUR", 0m, BankFixture.Token)).Value!;
        Account b = (await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).Value!;
        Account c = (await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).Value!;
        await service.DepositAsync(c.Id, 50m, "x", BankFixture.Token);
        await service.CloseAsync(a.Id, BankFixture.Token);
        IReadOnlyList<AccountSummary> summaries = await service.SummariesAsync(customer.Id, BankFixture.Token);
        Assert.Equal(new[] { c.Id, b.Id }, summaries.Select(s => s.Id));
    }
}
