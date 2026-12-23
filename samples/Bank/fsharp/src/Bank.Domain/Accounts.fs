namespace Bank.Domain

open System

[<RequireQualifiedAccess>]
type AccountStatus =
    | Open
    | Frozen
    | Closed

[<RequireQualifiedAccess>]
type EntryKind =
    | Deposit
    | Withdrawal
    | TransferIn
    | TransferOut
    | Interest
    | Fee
    | Payment

    /// Whether a booking of this kind adds to the balance.
    member this.IsCredit =
        match this with
        | Deposit
        | TransferIn
        | Interest -> true
        | Withdrawal
        | TransferOut
        | Fee
        | Payment -> false

/// One booking on an account.
type LedgerEntry =
    {
        Id: Guid
        AccountId: Guid
        Amount: decimal
        Currency: string
        Kind: EntryKind
        BookedAt: DateTimeOffset
        Description: string
    }

    member this.SignedAmount = if this.Kind.IsCredit then this.Amount else -this.Amount

/// Thrown when an account cannot cover a debit.
[<Sealed>]
type InsufficientFundsException(account: Guid, requested: decimal, available: decimal) =
    inherit DomainException($"Account {account} has {available} available, {requested} requested.")

    member _.Requested = requested

    member _.Available = available

/// Thrown when an operation needs an account that is not open.
[<Sealed>]
type AccountNotOpenException(account: Guid, status: AccountStatus) =
    inherit DomainException($"Account {account} is {status}.")

/// An account, with its balance and status.
[<Sealed>]
type Account(id: Guid, customerId: Guid, product: string, currency: string, openedOn: DateOnly, ?overdraftLimit) =
    let mutable overdraftLimit = defaultArg overdraftLimit 0m
    let mutable balance = 0m
    let mutable status = AccountStatus.Open

    let ensureOpen () =
        if status <> AccountStatus.Open then
            raise (AccountNotOpenException(id, status))

    member _.Id = id

    member _.CustomerId = customerId

    member _.Product = product

    member _.Currency = currency

    member _.OpenedOn = openedOn

    member _.OverdraftLimit = overdraftLimit

    member _.Balance = balance

    member _.Status = status

    member _.Available = balance + overdraftLimit

    member _.Credit amount =
        ensureOpen ()

        if amount <= 0m then
            raise (DomainException "A credit must be positive.")

        balance <- balance + amount

    member this.Debit amount =
        ensureOpen ()

        if amount <= 0m then
            raise (DomainException "A debit must be positive.")

        if amount > this.Available then
            raise (InsufficientFundsException(id, amount, this.Available))

        balance <- balance - amount

    member _.Freeze() =
        if status = AccountStatus.Closed then
            raise (AccountNotOpenException(id, status))

        status <- AccountStatus.Frozen

    member _.Unfreeze() =
        if status = AccountStatus.Frozen then
            status <- AccountStatus.Open

    member _.Close() =
        if balance <> 0m then
            raise (DomainException $"Account {id} still holds {balance}.")

        status <- AccountStatus.Closed

    member _.ChangeOverdraft limit =
        if limit < 0m then
            raise (DomainException "An overdraft limit cannot be negative.")

        if balance < -limit then
            raise (DomainException "The balance is below the new limit.")

        overdraftLimit <- limit
