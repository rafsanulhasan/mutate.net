namespace Bank.Application.IntegrationTests.EndToEnd

open System
open Bank.Application.IntegrationTests
open Bank.Application.MonthEnd
open Bank.Domain
open Xunit

/// Whole-bank scenarios: every product opened for a customer, then month-end and reporting over all of them.
type MonthEndTests(bank: EndToEndFixture) =
    let services = bank.Services

    let customerWithEveryProduct () =
        let customer = bank.NewCustomer(income = 6000m)
        let request = Request.create customer.Id

        [
            services.Savings.Open(request 2000m 0)
            services.Checking.Open(request 2000m 0)
            services.TermDeposit.Open(request 2000m 12)
            services.Rewards.Open(request 2000m 0)
            services.Mortgage.Open(request 2000m 60)
            services.PersonalLoan.Open(request 2000m 36)
            services.CarLoan.Open(request 2000m 36)
            services.CreditCard.Open(request 2000m 36)
            services.Payments.Open(request 500m 0)
            services.Fraud.Open(request 500m 0)
            services.ForeignExchange.Open(request 500m 0)
            services.Compliance.Open(request 500m 0)
        ]
        |> List.iter (Outcome.value >> ignore)

        customer

    [<Fact>]
    member _.``Month end processes every product``() =
        customerWithEveryProduct () |> ignore
        let report = services.MonthEnd.Run(MonthEndProcessor.LastDayOf(2026, 6))
        let products = report.Products |> List.map _.Product
        Assert.Equal(12, products.Length)
        Assert.True(report.Contracts >= 12)
        Assert.True(report.TotalCredited > 0m)
        Assert.True(report.TotalCharged > 0m)
        Assert.True report.Largest.IsSome
        Assert.Equal<string list>(List.sort products, products)

    [<Fact>]
    member _.``Reporting shows exposure per product and risk``() =
        let customer = customerWithEveryProduct ()
        let exposure = services.Reporting.Exposure()
        Assert.Equal(12, exposure.Length)
        Assert.All(exposure, fun line -> Assert.True(line.Amount > 0m && line.Contracts > 0))
        Assert.True(services.Reporting.ExposureByRisk()[RiskRating.Low] > 0m)

        let top = services.Reporting.TopCustomers 3
        Assert.Equal(3, top.Length)
        Assert.True(snd top[0] >= snd top[1])
        Assert.Contains(customer.Id, services.Reporting.TopCustomers 1000 |> List.map fst)

    [<Fact>]
    member _.``Month end is refused mid month``() =
        Assert.Throws<ArgumentException>(fun () -> services.MonthEnd.Run(DateOnly(2026, 6, 15)) |> ignore)
        |> ignore

    [<Theory>]
    [<InlineData(2026, 2, 28)>]
    [<InlineData(2028, 2, 29)>]
    [<InlineData(2026, 12, 31)>]
    member _.``Last day of a month`` (year: int) (month: int) (day: int) =
        Assert.Equal(DateOnly(year, month, day), MonthEndProcessor.LastDayOf(year, month))

    interface IClassFixture<EndToEndFixture>
