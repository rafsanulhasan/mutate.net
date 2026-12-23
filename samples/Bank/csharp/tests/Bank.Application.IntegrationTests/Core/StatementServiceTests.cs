using Bank.Application.Accounts;
using Bank.Application.Statements;

namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class StatementServiceTests(BankFixture fixture)
{
    [Fact]
    public async Task A_statement_totals_the_month()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService accounts = fixture.Get<AccountService>(scope);
        Account account = (await accounts.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).Value!;
        await accounts.DepositAsync(account.Id, 500m, "salary", BankFixture.Token);
        await accounts.WithdrawAsync(account.Id, 120m, "groceries", BankFixture.Token);
        await accounts.DepositAsync(account.Id, 20m, "refund", BankFixture.Token);
        await fixture.Get<ILedger>(scope).PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, 100m, "EUR", EntryKind.Deposit, BankFixture.Now.AddMonths(-1), "earlier"), BankFixture.Token);

        Result<Statement> statement = await fixture.Get<StatementService>(scope).BuildAsync(account.Id, 2026, 6, BankFixture.Token);
        Statement s = statement.Value!;
        Assert.Equal(100m, s.Opening);
        Assert.Equal(500m, s.Closing);
        Assert.Equal(520m, s.Credits);
        Assert.Equal(120m, s.Debits);
        Assert.Equal(3, s.Lines.Count);
        Assert.Equal(520m, s.ByKind[EntryKind.Deposit]);
        string text = StatementService.Render(s);
        Assert.Contains("Statement 2026-06", text, StringComparison.Ordinal);
        Assert.Contains("Closing balance 500.00", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public async Task The_month_must_exist(int month)
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<StatementService>(scope).BuildAsync(Guid.NewGuid(), 2026, month, BankFixture.Token)).HasError("month.invalid"));
    }

    [Fact]
    public async Task Unknown_accounts_have_no_statement()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<StatementService>(scope).BuildAsync(Guid.NewGuid(), 2026, 6, BankFixture.Token)).HasError("account.notFound"));
    }
}
