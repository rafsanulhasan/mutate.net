module Bank.Domain.UnitTests.AccountTests

open System
open Bank.Domain
open Xunit

let private accountWithOverdraft overdraft =
    Account(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", DateOnly(2026, 1, 1), overdraft)

let private newAccount () =
    Account(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", DateOnly(2026, 1, 1))

[<Fact>]
let ``Credit and debit`` () =
    let account = accountWithOverdraft 100m
    account.Credit 50m
    account.Debit 120m
    Assert.Equal(-70m, account.Balance)
    Assert.Equal(30m, account.Available)

    let error =
        Assert.Throws<InsufficientFundsException>(fun () -> account.Debit 30.01m)

    Assert.Equal(30m, error.Available)

[<Theory>]
[<InlineData("0")>]
[<InlineData("-1")>]
let ``Amounts must be positive`` (amount: string) =
    let account = newAccount ()

    Assert.Throws<DomainException>(fun () -> account.Credit(decimal amount))
    |> ignore

    Assert.Throws<DomainException>(fun () -> account.Debit(decimal amount))
    |> ignore

[<Fact>]
let ``Frozen and closed accounts`` () =
    let account = newAccount ()
    account.Freeze()

    Assert.Throws<AccountNotOpenException>(fun () -> account.Credit 1m) |> ignore
    account.Unfreeze()
    account.Credit 1m
    Assert.Throws<DomainException>(fun () -> account.Close()) |> ignore
    account.Debit 1m
    account.Close()
    Assert.Equal(AccountStatus.Closed, account.Status)
    Assert.Throws<AccountNotOpenException>(fun () -> account.Freeze()) |> ignore

[<Fact>]
let ``Overdraft changes`` () =
    let account = accountWithOverdraft 100m
    account.Debit 80m

    for limit in [ 50m; -1m ] do
        Assert.Throws<DomainException>(fun () -> account.ChangeOverdraft limit)
        |> ignore

    account.ChangeOverdraft 80m
    Assert.Equal(0m, account.Available)

[<Fact>]
let ``Ledger entries know their sign`` () =
    let credit =
        {
            Id = Guid.NewGuid()
            AccountId = Guid.NewGuid()
            Amount = 5m
            Currency = "EUR"
            Kind = EntryKind.Interest
            BookedAt = DateTimeOffset.UnixEpoch
            Description = "i"
        }

    let debit = { credit with Kind = EntryKind.Fee }
    Assert.Equal(5m, credit.SignedAmount)
    Assert.Equal(-5m, debit.SignedAmount)
