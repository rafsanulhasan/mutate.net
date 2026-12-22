using Bank.Domain;

namespace Bank.Application.Accounts;

public sealed record AccountSummary(Guid Id, string Product, string Currency, decimal Balance, decimal Available, AccountStatus Status);

/// <summary>Opens accounts and books deposits and withdrawals.</summary>
public sealed class AccountService(ICustomerRepository customers, IAccountRepository accounts, ILedger ledger, IClock clock)
{
    public const decimal DailyWithdrawalLimit = 5000m;

    public async Task<Result<Account>> OpenAsync(Guid customerId, string product, string currency, decimal overdraft = 0m, CancellationToken cancellationToken = default)
    {
        Customer? customer = await customers.GetAsync(customerId, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result<Account>.Fail(Error.NotFound("customer"));
        }

        if (!Currencies.IsSupported(currency))
        {
            return Result<Account>.Fail(new Error("currency.unsupported", $"{currency} is not supported."));
        }

        if (overdraft > 0m && (customer.Risk >= RiskRating.High || !customer.IsAdultOn(clock.Today)))
        {
            return Result<Account>.Fail(new Error("overdraft.notAllowed", "No overdraft for this customer."));
        }

        IReadOnlyList<Account> existing = await accounts.ByCustomerAsync(customerId, cancellationToken).ConfigureAwait(false);
        if (existing.Count(a => a.Status != AccountStatus.Closed) >= 10)
        {
            return Result<Account>.Fail(new Error("account.tooMany", "A customer may hold at most 10 open accounts."));
        }

        var account = new Account(Guid.NewGuid(), customerId, product, currency, clock.Today, overdraft);
        await accounts.AddAsync(account, cancellationToken).ConfigureAwait(false);
        return Result<Account>.Ok(account);
    }

    public async Task<Result<decimal>> DepositAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
        {
            return Result<decimal>.Fail(new Error("amount.positive", "The amount must be positive."));
        }

        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<decimal>.Fail(Error.NotFound("account"));
        }

        if (account.Status != AccountStatus.Open)
        {
            return Result<decimal>.Fail(new Error("account.notOpen", $"The account is {account.Status}."));
        }

        account.Credit(amount);
        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, amount, account.Currency, EntryKind.Deposit, clock.Now, description), cancellationToken).ConfigureAwait(false);
        return Result<decimal>.Ok(account.Balance);
    }

    public async Task<Result<decimal>> WithdrawAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
        {
            return Result<decimal>.Fail(new Error("amount.positive", "The amount must be positive."));
        }

        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<decimal>.Fail(Error.NotFound("account"));
        }

        if (account.Status != AccountStatus.Open)
        {
            return Result<decimal>.Fail(new Error("account.notOpen", $"The account is {account.Status}."));
        }

        IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        decimal today = entries
            .Where(e => e.Kind == EntryKind.Withdrawal && DateOnly.FromDateTime(e.BookedAt.UtcDateTime) == clock.Today)
            .Sum(e => e.Amount);
        if (today + amount > DailyWithdrawalLimit)
        {
            return Result<decimal>.Fail(new Error("limit.daily", $"The daily limit of {DailyWithdrawalLimit} would be exceeded."));
        }

        if (amount > account.Available)
        {
            return Result<decimal>.Fail(new Error("funds.insufficient", $"Only {account.Available} is available."));
        }

        account.Debit(amount);
        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, amount, account.Currency, EntryKind.Withdrawal, clock.Now, description), cancellationToken).ConfigureAwait(false);
        return Result<decimal>.Ok(account.Balance);
    }

    public async Task<IReadOnlyList<AccountSummary>> SummariesAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Account> held = await accounts.ByCustomerAsync(customerId, cancellationToken).ConfigureAwait(false);
        return held
            .Where(a => a.Status != AccountStatus.Closed)
            .OrderBy(a => a.Product, StringComparer.Ordinal)
            .ThenByDescending(a => a.Balance)
            .Select(a => new AccountSummary(a.Id, a.Product, a.Currency, a.Balance, a.Available, a.Status))
            .ToList();
    }

    public async Task<Result<bool>> CloseAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<bool>.Fail(Error.NotFound("account"));
        }

        if (account.Balance != 0m)
        {
            return Result<bool>.Fail(new Error("account.notEmpty", "Empty the account before closing it."));
        }

        account.Close();
        return Result<bool>.Ok(true);
    }
}
