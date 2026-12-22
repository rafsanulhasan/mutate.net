namespace Bank.Domain;

/// <summary>A broken business rule.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>Thrown when an account cannot cover a debit.</summary>
public sealed class InsufficientFundsException(Guid account, decimal requested, decimal available)
    : DomainException($"Account {account} has {available} available, {requested} requested.")
{
    public decimal Requested { get; } = requested;

    public decimal Available { get; } = available;
}

/// <summary>Thrown when an operation needs an account that is not open.</summary>
public sealed class AccountNotOpenException(Guid account, AccountStatus status)
    : DomainException($"Account {account} is {status}.");
