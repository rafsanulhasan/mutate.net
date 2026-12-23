module Bank.Application.UnitTests.CarLoan.CarLoanCalculatorTests

open Bank.Application.CarLoan
open Bank.Domain
open Xunit

let aprs =
    TheoryData<RiskRating, int, decimal>(
        struct (RiskRating.Low, 12, 0.0550m),
        struct (RiskRating.Medium, 49, 0.0750m),
        struct (RiskRating.High, 48, 0.0950m),
        struct (RiskRating.Prohibited, 60, 0.1200m)
    )

[<Theory; MemberData(nameof aprs)>]
let ``Apr adds risk and long term margins within bounds`` risk months expected =
    Assert.Equal(expected, CarLoanCalculator.apr risk months)

[<Theory>]
[<InlineData("10000", 12, "0.05", "856.07")>]
[<InlineData("250000", 240, "0.04", "1514.95")>]
[<InlineData("5000", 36, "0.12", "166.07")>]
let ``Monthly payment amortizes the principal`` (principal: string) months (rate: string) (expected: string) =
    let payment =
        CarLoanCalculator.monthlyPayment (decimal principal) months (decimal rate)

    Assert.InRange(payment, decimal expected - 0.02m, decimal expected + 0.02m)

[<Fact>]
let ``Zero rate splits the principal evenly`` () =
    Assert.Equal(100m, CarLoanCalculator.monthlyPayment 1200m 12 0m)

[<Fact>]
let ``Nothing to pay without principal or term`` () =
    Assert.Equal(0m, CarLoanCalculator.monthlyPayment 0m 12 0.05m)
    Assert.Equal(0m, CarLoanCalculator.monthlyPayment 1000m 0 0.05m)

[<Theory>]
[<InlineData("100", "4000", true)>]
[<InlineData("800.01", "4000", false)>]
let ``Affordability compares the payment with income`` (payment: string) (income: string) (expected: bool) =
    Assert.Equal(expected, CarLoanCalculator.isAffordable (decimal payment) (decimal income))

[<Fact>]
let ``Schedule pays off the loan`` () =
    let lines = CarLoanCalculator.schedule 6000m 24 0.06m
    Assert.Equal(24, lines.Length)
    Assert.Equal(0m, (List.last lines).Remaining)
    Assert.Equal(30m, lines[0].Interest)
    Assert.Equal(6000m, lines |> List.sumBy _.Principal)
