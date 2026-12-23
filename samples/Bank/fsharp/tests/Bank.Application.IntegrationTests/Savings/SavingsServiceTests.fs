namespace Bank.Application.IntegrationTests.Savings

open System
open Bank.Application
open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type SavingsServiceTests(bank: BankFixture) =
    let service = bank.Services.Savings

    [<Fact>]
    member _.``Quote for an eligible customer succeeds``() =
        let customer = bank.NewCustomer()
        let quote = service.Quote(Request.create customer.Id 2000m 0) |> Outcome.value
        Assert.Equal(2000m, quote.Amount)
        Assert.Equal(ProductTier.Bronze, quote.Tier)
        Assert.False quote.ManualReview
        Assert.Equal(0.0150m, quote.Rate)
        Assert.Equal(2.50m, quote.MonthlyAmount)

    [<Fact>]
    member _.``Quote for an unknown customer fails``() =
        let quote = service.Quote(Request.create (Guid.NewGuid()) 2000m 0)
        Assert.True(quote |> Outcome.hasError "customer.notFound")

    [<Fact>]
    member _.``Quote for a customer outside the markets is refused``() =
        let customer = bank.NewCustomer(country = "PT")
        let quote = service.Quote(Request.create customer.Id 2000m 0)
        Assert.True(quote |> Outcome.hasError "customer.notEligible")

    [<Fact>]
    member _.``An invalid request is refused``() =
        let quote = service.Quote(Request.create (Guid.NewGuid()) 0m 0)
        Assert.True(quote |> Outcome.hasError "amount.positive")
        Assert.False(quote |> Outcome.hasError "customer.notFound")

    [<Fact>]
    member _.``Open books the contract and notifies``() =
        let customer = bank.NewCustomer()
        let contract = service.Open(Request.create customer.Id 2000m 0) |> Outcome.value
        Assert.Equal("SAV7", contract.Product)
        Assert.Equal(DateOnly(2026, 6, 15), contract.StartsOn)
        Assert.Equal(2000m, (bank.Account contract.AccountId).Balance)

        Assert.Contains(
            bank.Notifications.Sent,
            fun sent -> sent.Customer = customer.Id && sent.Template = "SAV7.opened"
        )

        let store = bank.Ports.Contracts |> List.find (fun store -> store.Product = "SAV7")
        Assert.Single(store.ByCustomer customer.Id) |> ignore

type SavingsMonthEndTests(bank: SlowBankFixture) =
    [<Fact>]
    member _.``Month end books interest and fees for open contracts``() =
        let customer = bank.NewCustomer()
        let service = bank.Services.Savings
        service.Open(Request.create customer.Id 2000m 0) |> Outcome.value |> ignore
        let result = (service :> IMonthEndParticipant).ApplyMonthEnd(DateOnly(2026, 6, 30))
        Assert.Equal(1, result.Contracts)
        Assert.Equal(2.50m, result.Credited)
        Assert.Equal(0.00m, result.Charged)

    interface IClassFixture<SlowBankFixture>

type SavingsFeeTests(bank: SlowBankFixture) =
    [<Theory>]
    [<InlineData(1999, 1)>]
    [<InlineData(2000, 0)>]
    member _.``A fee takes no more than is available`` (withdrawn: int) (booked: int) =
        let customer = bank.NewCustomer()
        let service = bank.Services.Savings
        let contract = service.Open(Request.create customer.Id 2000m 0) |> Outcome.value

        bank.Services.Accounts.Withdraw(contract.AccountId, decimal withdrawn, "cash")
        |> Outcome.value
        |> ignore

        let result = (service :> IMonthEndParticipant).ApplyMonthEnd(DateOnly(2026, 6, 30))
        Assert.Equal(0m, (bank.Account contract.AccountId).Balance)
        Assert.Equal(0m, bank.Ports.Ledger.ForAccount contract.AccountId |> List.sumBy _.SignedAmount)
        Assert.Equal(decimal booked, result.Charged)

    interface IClassFixture<SlowBankFixture>
