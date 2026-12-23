namespace Bank.Domain;

public enum AccountStatus
{
    Open,
    Frozen,
    Closed,
}

public enum EntryKind
{
    Deposit,
    Withdrawal,
    TransferIn,
    TransferOut,
    Interest,
    Fee,
    Payment,
}

/// <summary>One booking on an account.</summary>
public sealed record LedgerEntry(Guid Id, Guid AccountId, decimal Amount, string Currency, EntryKind Kind, DateTimeOffset BookedAt, string Description)
{
    public bool IsCredit => Kind is EntryKind.Deposit or EntryKind.TransferIn or EntryKind.Interest;

    public decimal SignedAmount => IsCredit ? Amount : -Amount;
}

/// <summary>An account, with its balance and status.</summary>
public sealed class Account(Guid id, Guid customerId, string product, string currency, DateOnly openedOn, decimal overdraftLimit = 0m)
{
    public Guid Id { get; } = id;

    public Guid CustomerId { get; } = customerId;

    public string Product { get; } = product;

    public string Currency { get; } = currency;

    public DateOnly OpenedOn { get; } = openedOn;

    public decimal OverdraftLimit { get; private set; } = overdraftLimit;

    public decimal Balance { get; private set; }

    public AccountStatus Status { get; private set; } = AccountStatus.Open;

    public decimal Available => Balance + OverdraftLimit;

    public void Credit(decimal amount)
    {
        EnsureOpen();
        if (amount <= 0m)
        {
            throw new DomainException("A credit must be positive.");
        }

        Balance += amount;
    }

    public void Debit(decimal amount)
    {
        EnsureOpen();
        if (amount <= 0m)
        {
            throw new DomainException("A debit must be positive.");
        }

        if (amount > Available)
        {
            throw new InsufficientFundsException(Id, amount, Available);
        }

        Balance -= amount;
    }

    public void Freeze()
    {
        if (Status == AccountStatus.Closed)
        {
            throw new AccountNotOpenException(Id, Status);
        }

        Status = AccountStatus.Frozen;
    }

    public void Unfreeze()
    {
        if (Status == AccountStatus.Frozen)
        {
            Status = AccountStatus.Open;
        }
    }

    public void Close()
    {
        if (Balance != 0m)
        {
            throw new DomainException($"Account {Id} still holds {Balance}.");
        }

        Status = AccountStatus.Closed;
    }

    public void ChangeOverdraft(decimal limit)
    {
        if (limit < 0m)
        {
            throw new DomainException("An overdraft limit cannot be negative.");
        }

        if (Balance < -limit)
        {
            throw new DomainException("The balance is below the new limit.");
        }

        OverdraftLimit = limit;
    }

    private void EnsureOpen()
    {
        if (Status != AccountStatus.Open)
        {
            throw new AccountNotOpenException(Id, Status);
        }
    }
}
