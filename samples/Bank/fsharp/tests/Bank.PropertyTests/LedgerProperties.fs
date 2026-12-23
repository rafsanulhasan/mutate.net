module Bank.PropertyTests.LedgerProperties

open System
open Bank.Application
open Bank.Application.MonthEnd
open Bank.Application.Transfers
open Bank.Domain
open Bank.Infrastructure
open FsCheck.FSharp
open FsCheck.Xunit

/// One thing a customer or the back office does with two accounts; an index tells which.
type Operation =
    | Deposit of account: int * amount: decimal
    | Withdraw of account: int * amount: decimal
    | Transfer of source: int * amount: decimal * instant: bool
    | Freeze of account: int
    | Unfreeze of account: int

let private operations =
    let account = Gen.choose (0, 1)

    let amount =
        Gen.choose (-100, 100_000) |> Gen.map (fun cents -> decimal cents / 100m)

    Gen.frequency
        [
            4, Gen.map2 (fun account amount -> Deposit(account, amount)) account amount
            4, Gen.map2 (fun account amount -> Withdraw(account, amount)) account amount
            4,
            Gen.map3
                (fun source amount instant -> Transfer(source, amount, instant))
                account
                amount
                (Gen.elements [ false; true ])
            1, Gen.map Freeze account
            2, Gen.map Unfreeze account
        ]
    |> Gen.listOf

let private value (outcome: Outcome<'T>) =
    match outcome with
    | Ok value -> value
    | Error errors -> failwithf "Refused with %A" errors

let private now = DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero)

let private openBank () =
    InMemoryBank
        { InfrastructureOptions.Default with
            FixedNow = Some now
        }

let private newCustomer (bank: InMemoryBank) =
    bank.Services.Customers.Register
        {
            Name = "P"
            DateOfBirth = DateOnly(1985, 3, 1)
            Country = "NL"
            Segment = Segment.Retail
            MonthlyIncome = 9000m
        }
    |> value

let private openAccounts (bank: InMemoryBank) currencies : Account[] =
    let customer = newCustomer bank

    [|
        for currency in currencies -> bank.Services.Accounts.Open(customer.Id, "CUR", currency, 250m) |> value
    |]

let private run (bank: InMemoryBank) (accounts: Account[]) operation =
    let services = bank.Services

    match operation with
    | Deposit(account, amount) ->
        services.Accounts.Deposit(accounts[account].Id, amount, "deposit")
        |> Result.map ignore
    | Withdraw(account, amount) ->
        services.Accounts.Withdraw(accounts[account].Id, amount, "withdrawal")
        |> Result.map ignore
    | Transfer(source, amount, instant) ->
        services.Transfers.Transfer
            {
                From = accounts[source].Id
                To = accounts[1 - source].Id
                Amount = amount
                Reference = "transfer"
                Instant = instant
            }
        |> Result.map ignore
    | Freeze account -> Ok(accounts[account].Freeze())
    | Unfreeze account -> Ok(accounts[account].Unfreeze())

let private booked (bank: InMemoryBank) (account: Account) =
    bank.Ports.Ledger.ForAccount account.Id |> List.sumBy _.SignedAmount

[<Property>]
let ``The ledger adds up to the balance after any series of operations`` () =
    Prop.forAll (Arb.fromGen operations) (fun operations ->
        let bank = openBank ()
        let accounts = openAccounts bank [ "EUR"; "USD" ]
        let balances () = accounts |> Array.map _.Balance

        operations
        |> List.forall (fun operation ->
            let before = balances ()
            let outcome = run bank accounts operation

            accounts
            |> Array.forall (fun account -> booked bank account = account.Balance && account.Available >= 0m)
            && (outcome.IsOk || before = balances ())))

[<Property>]
let ``A transfer conserves the money but for its fee`` () =
    let cases =
        Gen.zip3 (Gen.choose (1, 200_000)) (Gen.choose (1, 200_000)) (Gen.elements [ false; true ])
        |> Arb.fromGen

    Prop.forAll cases (fun (balance, amount, instant) ->
        let bank = openBank ()
        let accounts = openAccounts bank [ "EUR"; "EUR" ]
        accounts[0].Credit(decimal balance / 100m)
        let total () = accounts |> Array.sumBy _.Balance
        let before = total ()

        let outcome =
            bank.Services.Transfers.Transfer
                {
                    From = accounts[0].Id
                    To = accounts[1].Id
                    Amount = decimal amount / 100m
                    Reference = "transfer"
                    Instant = instant
                }

        match outcome with
        | Ok receipt ->
            total () = before - receipt.Fee
            && receipt.Credited = decimal amount / 100m
            && (receipt.Fee > 0m) = instant
        | Error _ -> total () = before)

[<Property>]
let ``A statement leads from the opening to the closing balance`` () =
    Prop.forAll (Arb.fromGen operations) (fun operations ->
        let bank = openBank ()
        let accounts = openAccounts bank [ "EUR"; "EUR" ]

        for operation in operations do
            run bank accounts operation |> ignore

        let account = accounts[0]
        let june = bank.Services.Statements.Build(account.Id, 2026, 6) |> value
        let july = bank.Services.Statements.Build(account.Id, 2026, 7) |> value
        let last = june.Lines |> List.tryLast |> Option.map _.Balance

        june.Closing = june.Opening + june.Credits - june.Debits
        && june.Closing = account.Balance
        && Option.defaultValue june.Opening last = june.Closing
        && Seq.sum june.ByKind.Values = june.Credits + june.Debits
        && july.Opening = june.Closing
        && july.Lines.IsEmpty)

[<Property(MaxTest = 25)>]
let ``Every product keeps its ledger and its account equal through the months`` () =
    let cases =
        Gen.zip (Gen.choose (10_000, 100_000)) (Gen.choose (1, 12)) |> Arb.fromGen

    Prop.forAll cases (fun (cents, months) ->
        let bank = openBank ()
        let services = bank.Services
        let customer = newCustomer bank

        let request term =
            {
                CustomerId = customer.Id
                Amount = decimal cents / 100m
                TermMonths = term
                Currency = "EUR"
                Purpose = None
            }

        let contracts =
            [
                services.Savings.Open(request 0)
                services.Checking.Open(request 0)
                services.TermDeposit.Open(request 36)
                services.Rewards.Open(request 0)
                services.Mortgage.Open(request 60)
                services.PersonalLoan.Open(request 36)
                services.CarLoan.Open(request 36)
                services.CreditCard.Open(request 36)
                services.Payments.Open(request 0)
                services.Fraud.Open(request 0)
                services.ForeignExchange.Open(request 0)
                services.Compliance.Open(request 0)
            ]
            |> List.map value

        let accountOf (contract: ProductContract) =
            (bank.Ports.Accounts.Get contract.AccountId).Value

        [ 0 .. months - 1 ]
        |> List.forall (fun month ->
            let balance () =
                contracts |> List.sumBy (fun contract -> (accountOf contract).Balance)

            let before = balance ()
            let firstOfMonth = DateOnly(2026, 6, 1).AddMonths month

            let report =
                services.MonthEnd.Run(MonthEndProcessor.LastDayOf(firstOfMonth.Year, firstOfMonth.Month))

            balance () = before + report.TotalCredited - report.TotalCharged
            && contracts
               |> List.forall (fun contract -> booked bank (accountOf contract) = (accountOf contract).Balance)))
