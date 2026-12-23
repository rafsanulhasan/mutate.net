namespace Bank.Application.IntegrationTests.Checking

open System
open Bank.Application
open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type CheckingServiceTests(bank: BankFixture) =
    let service = bank.Services.Checking

    [<Fact>]
    member _.``Quote for an eligible customer succeeds``() =
        let customer = bank.NewCustomer()
        let quote = service.Quote(Request.create customer.Id 2000m 0) |> Outcome.value
        Assert.Equal(2000m, quote.Amount)
        Assert.Equal(ProductTier.Bronze, quote.Tier)
        Assert.False quote.ManualReview
        Assert.Equal(0.0010m, quote.Rate)
        Assert.Equal(0.17m, quote.MonthlyAmount)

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
        Assert.Equal("CHE8", contract.Product)
        Assert.Equal(DateOnly(2026, 6, 15), contract.StartsOn)
        Assert.Equal(2000m, (bank.Account contract.AccountId).Balance)

        Assert.Contains(
            bank.Notifications.Sent,
            fun sent -> sent.Customer = customer.Id && sent.Template = "CHE8.opened"
        )

        let store = bank.Ports.Contracts |> List.find (fun store -> store.Product = "CHE8")
        Assert.Single(store.ByCustomer customer.Id) |> ignore

type CheckingMonthEndTests(bank: SlowBankFixture) =
    [<Fact>]
    member _.``Month end books interest and fees for open contracts``() =
        let customer = bank.NewCustomer()
        let service = bank.Services.Checking
        service.Open(Request.create customer.Id 2000m 0) |> Outcome.value |> ignore
        let result = (service :> IMonthEndParticipant).ApplyMonthEnd(DateOnly(2026, 6, 30))
        Assert.Equal(1, result.Contracts)
        Assert.Equal(0.17m, result.Credited)
        Assert.Equal(0.00m, result.Charged)

    interface IClassFixture<SlowBankFixture>
