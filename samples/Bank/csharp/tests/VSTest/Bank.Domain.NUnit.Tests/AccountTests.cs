using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class AccountTests
{
    private static Account New(decimal overdraft = 0m) => new(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", new DateOnly(2026, 1, 1), overdraft);

    [Test]
    public void Credit_and_debit()
    {
        Account account = New(overdraft: 100m);
        account.Credit(50m);
        account.Debit(120m);
        Assert.That(account.Balance, Is.EqualTo(-70m));
        Assert.That(account.Available, Is.EqualTo(30m));
        InsufficientFundsException ex = Assert.Throws<InsufficientFundsException>(() => account.Debit(30.01m))!;
        Assert.That(ex.Available, Is.EqualTo(30m));
    }

    [TestCase("0")]
    [TestCase("-1")]
    public void Amounts_must_be_positive(string amount)
    {
        Account account = New();
        decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(() => account.Credit(value), Throws.TypeOf<DomainException>());
        Assert.That(() => account.Debit(value), Throws.TypeOf<DomainException>());
    }

    [Test]
    public void Frozen_and_closed_accounts()
    {
        Account account = New();
        account.Freeze();
        Assert.That(() => account.Credit(1m), Throws.TypeOf<AccountNotOpenException>());
        account.Unfreeze();
        account.Credit(1m);
        Assert.That(account.Close, Throws.TypeOf<DomainException>());
        account.Debit(1m);
        account.Close();
        Assert.That(account.Status, Is.EqualTo(AccountStatus.Closed));
        Assert.That(account.Freeze, Throws.TypeOf<AccountNotOpenException>());
    }

    [Test]
    public void Overdraft_changes()
    {
        Account account = New(overdraft: 100m);
        account.Debit(80m);
        Assert.That(() => account.ChangeOverdraft(50m), Throws.TypeOf<DomainException>());
        Assert.That(() => account.ChangeOverdraft(-1m), Throws.TypeOf<DomainException>());
        account.ChangeOverdraft(80m);
        Assert.That(account.Available, Is.EqualTo(0m));
    }

    [Test]
    public void Ledger_entries_know_their_sign()
    {
        var credit = new LedgerEntry(Guid.NewGuid(), Guid.NewGuid(), 5m, "EUR", EntryKind.Interest, DateTimeOffset.UnixEpoch, "i");
        var debit = credit with { Kind = EntryKind.Fee };
        Assert.That(credit.SignedAmount, Is.EqualTo(5m));
        Assert.That(debit.SignedAmount, Is.EqualTo(-5m));
    }
}
