using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class AccountTests
{
    private static Account New(decimal overdraft = 0m) => new(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", new DateOnly(2026, 1, 1), overdraft);

    [Test]
    public async Task Credit_and_debit()
    {
        Account account = New(overdraft: 100m);
        account.Credit(50m);
        account.Debit(120m);
        await Assert.That(account.Balance).IsEqualTo(-70m);
        await Assert.That(account.Available).IsEqualTo(30m);
        InsufficientFundsException ex = Assert.ThrowsExactly<InsufficientFundsException>(() => account.Debit(30.01m));
        await Assert.That(ex.Available).IsEqualTo(30m);
    }

    [Test]
    [Arguments("0")]
    [Arguments("-1")]
    public void Amounts_must_be_positive(string amount)
    {
        Account account = New();
        decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.ThrowsExactly<DomainException>(() => account.Credit(value));
        Assert.ThrowsExactly<DomainException>(() => account.Debit(value));
    }

    [Test]
    public async Task Frozen_and_closed_accounts()
    {
        Account account = New();
        account.Freeze();
        Assert.ThrowsExactly<AccountNotOpenException>(() => account.Credit(1m));
        account.Unfreeze();
        account.Credit(1m);
        Assert.ThrowsExactly<DomainException>(account.Close);
        account.Debit(1m);
        account.Close();
        await Assert.That(account.Status).IsEqualTo(AccountStatus.Closed);
        Assert.ThrowsExactly<AccountNotOpenException>(account.Freeze);
    }

    [Test]
    public async Task Overdraft_changes()
    {
        Account account = New(overdraft: 100m);
        account.Debit(80m);
        Assert.ThrowsExactly<DomainException>(() => account.ChangeOverdraft(50m));
        Assert.ThrowsExactly<DomainException>(() => account.ChangeOverdraft(-1m));
        account.ChangeOverdraft(80m);
        await Assert.That(account.Available).IsEqualTo(0m);
    }

    [Test]
    public async Task Ledger_entries_know_their_sign()
    {
        var credit = new LedgerEntry(Guid.NewGuid(), Guid.NewGuid(), 5m, "EUR", EntryKind.Interest, DateTimeOffset.UnixEpoch, "i");
        var debit = credit with { Kind = EntryKind.Fee };
        await Assert.That(credit.SignedAmount).IsEqualTo(5m);
        await Assert.That(debit.SignedAmount).IsEqualTo(-5m);
    }
}
