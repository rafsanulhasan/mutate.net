namespace Bank.Application.IntegrationTests.Core

open System
open Bank.Application.IntegrationTests
open Bank.Application.Statements
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type StatementServiceTests(bank: BankFixture) =
    let service = bank.Services.Statements

    [<Fact>]
    member _.``A statement totals the month``() =
        let customer = bank.NewCustomer()
        let accounts = bank.Services.Accounts
        let account = accounts.Open(customer.Id, "CUR", "EUR", 0m) |> Outcome.value
        accounts.Deposit(account.Id, 500m, "salary") |> Outcome.value |> ignore
        accounts.Withdraw(account.Id, 120m, "groceries") |> Outcome.value |> ignore
        accounts.Deposit(account.Id, 20m, "refund") |> Outcome.value |> ignore

        bank.Ports.Ledger.Post
            {
                Id = Guid.NewGuid()
                AccountId = account.Id
                Amount = 100m
                Currency = "EUR"
                Kind = EntryKind.Deposit
                BookedAt = TestBank.Now.AddMonths -1
                Description = "earlier"
            }

        let statement = service.Build(account.Id, 2026, 6) |> Outcome.value
        Assert.Equal(100m, statement.Opening)
        Assert.Equal(500m, statement.Closing)
        Assert.Equal(520m, statement.Credits)
        Assert.Equal(120m, statement.Debits)
        Assert.Equal(3, statement.Lines.Length)
        Assert.Equal(520m, statement.ByKind[EntryKind.Deposit])

        let text = StatementService.Render statement
        Assert.Contains("Statement 2026-06", text, StringComparison.Ordinal)
        Assert.Contains("Closing balance 500.00", text, StringComparison.Ordinal)

    [<Theory>]
    [<InlineData(0)>]
    [<InlineData(13)>]
    member _.``The month must exist``(month: int) =
        let statement = service.Build(Guid.NewGuid(), 2026, month)
        Assert.True(statement |> Outcome.hasError "month.invalid")

    [<Fact>]
    member _.``Unknown accounts have no statement``() =
        let statement = service.Build(Guid.NewGuid(), 2026, 6)
        Assert.True(statement |> Outcome.hasError "account.notFound")
