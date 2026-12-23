namespace Bank.Application.IntegrationTests.Core

open System
open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type AccountServiceTests(bank: BankFixture) =
    let service = bank.Services.Accounts

    let openAccount (deposit: decimal) (overdraft: decimal) =
        let customer = bank.NewCustomer()
        let account = service.Open(customer.Id, "CUR", "EUR", overdraft) |> Outcome.value

        if deposit > 0m then
            service.Deposit(account.Id, deposit, "salary") |> Outcome.value |> ignore

        account

    [<Fact>]
    member _.``Open refuses unknown customers and currencies``() =
        let customer = bank.NewCustomer()
        let unknown = service.Open(Guid.NewGuid(), "CUR", "EUR", 0m)
        Assert.True(unknown |> Outcome.hasError "customer.notFound")
        let unsupported = service.Open(customer.Id, "CUR", "XYZ", 0m)
        Assert.True(unsupported |> Outcome.hasError "currency.unsupported")

    [<Fact>]
    member _.``High risk customers get no overdraft``() =
        let customer =
            bank.NewCustomer(country = "PT", segment = Segment.Business, income = 0m)

        Assert.Equal(RiskRating.High, customer.Risk)
        let opened = service.Open(customer.Id, "CUR", "EUR", 500m)
        Assert.True(opened |> Outcome.hasError "overdraft.notAllowed")

    [<Fact>]
    member _.``A customer holds at most ten open accounts``() =
        let customer = bank.NewCustomer()

        for _ in 1..10 do
            Assert.True(service.Open(customer.Id, "CUR", "EUR", 0m).IsOk)

        let eleventh = service.Open(customer.Id, "CUR", "EUR", 0m)
        Assert.True(eleventh |> Outcome.hasError "account.tooMany")

    [<Fact>]
    member _.``Deposit and withdraw move the balance``() =
        let account = openAccount 1000m 0m
        Assert.Equal(Ok 750m, service.Withdraw(account.Id, 250m, "rent"))
        Assert.Equal(750m, account.Balance)

    [<Theory>]
    [<InlineData("0")>]
    [<InlineData("-5")>]
    member _.``Amounts must be positive``(amount: string) =
        let account = openAccount 0m 0m
        let deposit = service.Deposit(account.Id, decimal amount, "x")
        Assert.True(deposit |> Outcome.hasError "amount.positive")
        let withdrawal = service.Withdraw(account.Id, decimal amount, "x")
        Assert.True(withdrawal |> Outcome.hasError "amount.positive")

    [<Fact>]
    member _.``Withdrawals respect the daily limit``() =
        let account = openAccount 9000m 0m
        Assert.True(service.Withdraw(account.Id, 3000m, "a").IsOk)
        Assert.True(service.Withdraw(account.Id, 2000m, "b").IsOk)
        let over = service.Withdraw(account.Id, 0.01m, "c")
        Assert.True(over |> Outcome.hasError "limit.daily")

    [<Fact>]
    member _.``Withdrawals cannot exceed balance and overdraft``() =
        let account = openAccount 100m 50m
        let over = service.Withdraw(account.Id, 150.01m, "x")
        Assert.True(over |> Outcome.hasError "funds.insufficient")
        Assert.Equal(Ok -50m, service.Withdraw(account.Id, 150m, "x"))

    [<Fact>]
    member _.``Frozen accounts take no bookings``() =
        let account = openAccount 100m 0m
        account.Freeze()
        Assert.True(service.Deposit(account.Id, 1m, "x") |> Outcome.hasError "account.notOpen")
        Assert.True(service.Withdraw(account.Id, 1m, "x") |> Outcome.hasError "account.notOpen")
        account.Unfreeze()
        Assert.True(service.Deposit(account.Id, 1m, "x").IsOk)

    [<Fact>]
    member _.``Only empty accounts close``() =
        let account = openAccount 10m 0m
        Assert.True(service.Close account.Id |> Outcome.hasError "account.notEmpty")
        service.Withdraw(account.Id, 10m, "x") |> Outcome.value |> ignore
        Assert.True(service.Close(account.Id).IsOk)
        Assert.Equal(AccountStatus.Closed, account.Status)
        Assert.True(service.Close(Guid.NewGuid()) |> Outcome.hasError "account.notFound")

    [<Fact>]
    member _.``Summaries list open accounts by product then balance``() =
        let customer = bank.NewCustomer()

        let openProduct product =
            service.Open(customer.Id, product, "EUR", 0m) |> Outcome.value

        let a = openProduct "SAV"
        let b = openProduct "CUR"
        let c = openProduct "CUR"
        service.Deposit(c.Id, 50m, "x") |> Outcome.value |> ignore
        service.Close a.Id |> Outcome.value
        Assert.Equal<Guid list>([ c.Id; b.Id ], service.Summaries customer.Id |> List.map _.Id)
