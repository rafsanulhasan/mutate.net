namespace Bank.Application.IntegrationTests.Core

open System
open Bank.Application.Customers
open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type CustomerServiceTests(bank: BankFixture) =
    let service = bank.Services.Customers

    let registration name birthDate country =
        {
            Name = name
            DateOfBirth = birthDate
            Country = country
            Segment = Segment.Retail
            MonthlyIncome = 1000m
        }

    static member InitialRisks =
        TheoryData<string, Segment, decimal, RiskRating>(
            struct ("NL", Segment.Retail, 4000m, RiskRating.Low),
            struct ("NL", Segment.Business, 4000m, RiskRating.Medium),
            struct ("PT", Segment.Retail, 4000m, RiskRating.Medium),
            struct ("PT", Segment.Business, 0m, RiskRating.High),
            struct ("DE", Segment.Retail, 60000m, RiskRating.Medium),
            struct ("LU", Segment.Premier, 0m, RiskRating.Medium)
        )

    [<Theory; MemberData(nameof CustomerServiceTests.InitialRisks)>]
    member _.``Initial risk adds up points`` (country: string) segment income expected =
        let risk =
            CustomerService.InitialRisk
                { registration "A" (DateOnly(1980, 1, 1)) country with
                    Segment = segment
                    MonthlyIncome = income
                }

        Assert.Equal(expected, risk)

    [<Theory>]
    [<InlineData("", "NL", "name.required")>]
    [<InlineData("Ann", "nl", "country.format")>]
    [<InlineData("Ann", "XX", "country.sanctioned")>]
    member _.``Invalid registrations are refused`` (name: string) (country: string) (code: string) =
        let result = service.Register(registration name (DateOnly(1990, 1, 1)) country)
        Assert.True(result |> Outcome.hasError code)

    [<Fact>]
    member _.``A birth date in the future is refused``() =
        let result = service.Register(registration "Ann" (DateOnly(2027, 1, 1)) "NL")
        Assert.True(result |> Outcome.hasError "dob.future")

    [<Fact>]
    member _.``Registration trims the name and stores the customer``() =
        let customer =
            service.Register(registration "  Ann Smit " (DateOnly(1990, 1, 1)) "NL")
            |> Outcome.value

        Assert.Equal("Ann Smit", customer.Name)
        Assert.Equal(Some customer, bank.Ports.Customers.Get customer.Id)

    [<Fact>]
    member _.``Risk review raises the rating of deeply overdrawn customers``() =
        let customer = bank.NewCustomer(income = 100m)
        let accounts = bank.Services.Accounts
        let account = accounts.Open(customer.Id, "CUR", "EUR", 1000m) |> Outcome.value
        accounts.Withdraw(account.Id, 400m, "x") |> Outcome.value |> ignore
        let reviewed = service.ReviewRisk customer.Id |> Outcome.value
        Assert.Equal(RiskRating.Medium, reviewed.Risk)

    [<Fact>]
    member _.``Risk review lowers medium customers in good standing``() =
        let customer = bank.NewCustomer(segment = Segment.Business)
        Assert.Equal(RiskRating.Medium, customer.Risk)

        for product in [ "CUR"; "SAV" ] do
            bank.Services.Accounts.Open(customer.Id, product, "EUR", 0m)
            |> Outcome.value
            |> ignore

        let reviewed = service.ReviewRisk customer.Id |> Outcome.value
        Assert.Equal(RiskRating.Low, reviewed.Risk)
        Assert.True(service.ReviewRisk(Guid.NewGuid()) |> Outcome.hasError "customer.notFound")
