namespace Bank.Application.IntegrationTests.CarLoan

open System
open Bank.Application
open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type CarLoanServiceTests(bank: BankFixture) =
    let service = bank.Services.CarLoan

    [<Fact>]
    member _.``Quote for an eligible customer succeeds``() =
        let customer = bank.NewCustomer()
        let quote = service.Quote(Request.create customer.Id 2000m 36) |> Outcome.value
        Assert.Equal(2000m, quote.Amount)
        Assert.Equal(ProductTier.Bronze, quote.Tier)
        Assert.False quote.ManualReview
        Assert.Equal(0.0550m, quote.Rate)
        Assert.InRange(quote.MonthlyAmount, 60.37m, 60.41m)

    [<Fact>]
    member _.``Quote for an unknown customer fails``() =
        let quote = service.Quote(Request.create (Guid.NewGuid()) 2000m 36)
        Assert.True(quote |> Outcome.hasError "customer.notFound")

    [<Fact>]
    member _.``Quote for a customer outside the markets is refused``() =
        let customer = bank.NewCustomer(country = "PT")
        let quote = service.Quote(Request.create customer.Id 2000m 36)
        Assert.True(quote |> Outcome.hasError "customer.notEligible")

    [<Fact>]
    member _.``An invalid request is refused``() =
        let quote = service.Quote(Request.create (Guid.NewGuid()) 0m 36)
        Assert.True(quote |> Outcome.hasError "amount.positive")
        Assert.False(quote |> Outcome.hasError "customer.notFound")

    [<Fact>]
    member _.``Open books the contract and notifies``() =
        let customer = bank.NewCustomer()
        let contract = service.Open(Request.create customer.Id 2000m 36) |> Outcome.value
        Assert.Equal("CAR7", contract.Product)
        Assert.Equal(DateOnly(2026, 6, 15), contract.StartsOn)
        Assert.Equal(-2000m, (bank.Account contract.AccountId).Balance)

        Assert.Contains(
            bank.Notifications.Sent,
            fun sent -> sent.Customer = customer.Id && sent.Template = "CAR7.opened"
        )

        let store = bank.Ports.Contracts |> List.find (fun store -> store.Product = "CAR7")
        Assert.Single(store.ByCustomer customer.Id) |> ignore

type CarLoanMonthEndTests(bank: SlowBankFixture) =
    [<Fact>]
    member _.``Month end books interest and fees for open contracts``() =
        let customer = bank.NewCustomer()
        let service = bank.Services.CarLoan
        service.Open(Request.create customer.Id 2000m 36) |> Outcome.value |> ignore
        let result = (service :> IMonthEndParticipant).ApplyMonthEnd(DateOnly(2026, 6, 30))
        Assert.Equal(1, result.Contracts)
        Assert.InRange(result.Credited, 60.37m, 60.41m)
        Assert.True(result.Charged > 0m)

    interface IClassFixture<SlowBankFixture>
