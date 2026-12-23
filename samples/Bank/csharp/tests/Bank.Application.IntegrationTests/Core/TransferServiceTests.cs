using Bank.Application.Accounts;
using Bank.Application.Transfers;

namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class TransferServiceTests(BankFixture fixture)
{
    private async Task<(Account From, Account To)> AccountsAsync(string fromCurrency = "EUR", string toCurrency = "EUR", decimal balance = 1000m, string country = "NL", decimal income = 4000m)
    {
        Customer customer = await fixture.NewCustomerAsync(country: country, income: income);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService accounts = fixture.Get<AccountService>(scope);
        Account from = (await accounts.OpenAsync(customer.Id, "CUR", fromCurrency, 0m, BankFixture.Token)).Value!;
        Account to = (await accounts.OpenAsync(customer.Id, "CUR", toCurrency, 0m, BankFixture.Token)).Value!;
        if (balance > 0m)
        {
            await accounts.DepositAsync(from.Id, balance, "funding", BankFixture.Token);
        }

        return (from, to);
    }

    private async Task<Result<TransferReceipt>> TransferAsync(TransferRequest request)
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        return await fixture.Get<TransferService>(scope).TransferAsync(request, BankFixture.Token);
    }

    [Fact]
    public async Task A_transfer_moves_the_amount()
    {
        (Account from, Account to) = await AccountsAsync();
        Result<TransferReceipt> receipt = await TransferAsync(new TransferRequest(from.Id, to.Id, 300m, "rent"));
        Assert.True(receipt.IsSuccess);
        Assert.Equal(700m, from.Balance);
        Assert.Equal(300m, to.Balance);
        Assert.Equal(0m, receipt.Value!.Fee);
        Assert.Equal(1m, receipt.Value.Rate);
    }

    [Fact]
    public async Task Instant_transfers_cost_a_fee()
    {
        (Account from, Account to) = await AccountsAsync();
        Result<TransferReceipt> receipt = await TransferAsync(new TransferRequest(from.Id, to.Id, 100m, "now", Instant: true));
        Assert.Equal(0.50m, receipt.Value!.Fee);
        Assert.Equal(899.50m, from.Balance);
    }

    [Theory]
    [InlineData("EUR", "USD", "1000", "1086.96", "2.50")]
    [InlineData("GBP", "EUR", "200", "234.00", "2.00")]
    [InlineData("EUR", "JPY", "100", "16393", "2.00")]
    public async Task Cross_currency_transfers_convert_and_charge(string fromCurrency, string toCurrency, string amount, string credited, string fee)
    {
        (Account from, Account to) = await AccountsAsync(fromCurrency, toCurrency, balance: 5000m);
        Result<TransferReceipt> receipt = await TransferAsync(new TransferRequest(from.Id, to.Id, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), "fx"));
        Assert.True(receipt.IsSuccess, string.Join(", ", receipt.Errors.Select(e => e.Code)));
        Assert.Equal(decimal.Parse(credited, System.Globalization.CultureInfo.InvariantCulture), to.Balance);
        Assert.Equal(decimal.Parse(fee, System.Globalization.CultureInfo.InvariantCulture), receipt.Value!.Fee);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_reference_is_required(string reference)
    {
        (Account from, Account to) = await AccountsAsync(balance: 0m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 1m, reference))).HasError("reference.invalid"));
    }

    [Fact]
    public async Task Same_account_unknown_account_and_insufficient_funds_are_refused()
    {
        (Account from, Account to) = await AccountsAsync(balance: 50m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, from.Id, 1m, "x"))).HasError("transfer.sameAccount"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, Guid.NewGuid(), 1m, "x"))).HasError("account.notFound"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 50.01m, "x"))).HasError("funds.insufficient"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 0m, "x"))).HasError("amount.positive"));
    }

    [Fact]
    public async Task An_amount_that_converts_to_nothing_is_refused()
    {
        (Account from, Account to) = await AccountsAsync("JPY", "EUR", balance: 100m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 0.50m, "fx"))).HasError("amount.tooSmall"));
        Assert.Equal(100m, from.Balance);
    }

    [Fact]
    public async Task Large_transfers_of_high_risk_customers_need_review()
    {
        (Account from, Account to) = await AccountsAsync(balance: 20000m, country: "PT", income: 0m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 15000m, "big"))).HasError("transfer.review"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 14999m, "big"))).IsSuccess);
    }

    [Fact]
    public async Task A_batch_runs_instant_transfers_first_and_smallest_first()
    {
        (Account from, Account to) = await AccountsAsync(balance: 100m);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        IReadOnlyList<Result<TransferReceipt>> results = await fixture.Get<TransferService>(scope).BatchAsync(
        [
            new TransferRequest(from.Id, to.Id, 60m, "a"),
            new TransferRequest(from.Id, to.Id, 30m, "b", Instant: true),
            new TransferRequest(from.Id, to.Id, 50m, "c"),
        ], BankFixture.Token);
        Assert.Equal(new[] { true, true, false }, results.Select(r => r.IsSuccess));
        Assert.Equal(19.50m, from.Balance);
    }
}
