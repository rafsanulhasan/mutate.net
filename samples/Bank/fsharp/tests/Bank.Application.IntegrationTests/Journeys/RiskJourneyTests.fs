namespace Bank.Application.IntegrationTests.Journeys

open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

/// What the scoring products and the lenders refuse once they know the customer.
type RiskJourneyTests(bank: EmptyBankFixture) =
    let openContract code (customer: Customer) (amount: decimal) term =
        let desk = Product.forCode code bank.Services
        desk.Open(Request.create customer.Id amount term)

    [<Theory>]
    [<InlineData("PAY8", 10001)>]
    [<InlineData("FRA5", 5001)>]
    [<InlineData("FOR15", 20001)>]
    [<InlineData("COM10", 15001)>]
    member _.``A large amount from a new customer abroad is blocked`` (code: string) (amount: int) =
        let customer = bank.NewCustomer(country = "BE")
        let opened = openContract code customer (decimal amount) 0

        Assert.Equal<DomainError list>(
            [ DomainError.create "risk.blocked" "Blocked with a score of 80." ],
            Outcome.errors opened
        )

    [<Theory>]
    [<InlineData("PAY8", 2501)>]
    [<InlineData("FRA5", 1001)>]
    [<InlineData("FOR15", 5001)>]
    [<InlineData("COM10", 3001)>]
    member _.``A medium amount from a new customer is reviewed unless the product allows more``
        (code: string)
        (amount: int)
        =
        let customer = bank.NewCustomer()
        let opened = openContract code customer (decimal amount) 0
        Assert.Equal(code <> "FOR15", opened |> Outcome.hasError "review.required")

    [<Theory>]
    [<InlineData("MOR8", 60, "A payment of 217.76 is too high for the income.")>]
    [<InlineData("PER12", 60, "A payment of 234.23 is too high for the income.")>]
    [<InlineData("CAR7", 60, "A payment of 229.21 is too high for the income.")>]
    [<InlineData("CRE10", 36, "A payment of 415.40 is too high for the income.")>]
    member _.``A loan must fit the income`` (code: string) (term: int) (expected: string) =
        let customer = bank.NewCustomer(income = 400m)
        let opened = openContract code customer 12000m term
        Assert.Equal<DomainError list>([ DomainError.create "loan.unaffordable" expected ], Outcome.errors opened)

    interface IClassFixture<EmptyBankFixture>
