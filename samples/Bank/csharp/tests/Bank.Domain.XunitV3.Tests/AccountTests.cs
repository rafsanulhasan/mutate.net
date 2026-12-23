using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class AccountTests
{
    private static Account New(decimal overdraft = 0m) => new(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", new DateOnly(2026, 1, 1), overdraft);

    [Fact]
    public void Credit_and_debit()
    {
        Account account = New(overdraft: 100m);
        account.Credit(50m);
        account.Debit(120m);
        Assert.Equal(-70m, account.Balance);
        Assert.Equal(30m, account.Available);
        InsufficientFundsException ex = Assert.Throws<InsufficientFundsException>(() => account.Debit(30.01m));
        Assert.Equal(30m, ex.Available);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Amounts_must_be_positive(string amount)
    {
        Account account = New();
        decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Throws<DomainException>(() => account.Credit(value));
        Assert.Throws<DomainException>(() => account.Debit(value));
    }

    [Fact]
    public void Frozen_and_closed_accounts()
    {
        Account account = New();
        account.Freeze();
        Assert.Throws<AccountNotOpenException>(() => account.Credit(1m));
        account.Unfreeze();
        account.Credit(1m);
        Assert.Throws<DomainException>(account.Close);
        account.Debit(1m);
        account.Close();
        Assert.Equal(AccountStatus.Closed, account.Status);
        Assert.Throws<AccountNotOpenException>(account.Freeze);
    }

    [Fact]
    public void Overdraft_changes()
    {
        Account account = New(overdraft: 100m);
        account.Debit(80m);
        Assert.Throws<DomainException>(() => account.ChangeOverdraft(50m));
        Assert.Throws<DomainException>(() => account.ChangeOverdraft(-1m));
        account.ChangeOverdraft(80m);
        Assert.Equal(0m, account.Available);
    }

    [Fact]
    public void Ledger_entries_know_their_sign()
    {
        var credit = new LedgerEntry(Guid.NewGuid(), Guid.NewGuid(), 5m, "EUR", EntryKind.Interest, DateTimeOffset.UnixEpoch, "i");
        var debit = credit with { Kind = EntryKind.Fee };
        Assert.Equal(5m, credit.SignedAmount);
        Assert.Equal(-5m, debit.SignedAmount);
    }
}
