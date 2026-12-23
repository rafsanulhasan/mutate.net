module Bank.Application.UnitTests.Checking.CheckingCalculatorTests

open Bank.Application.Checking
open Xunit

[<Theory>]
[<InlineData("2499", 0, "0.0010")>]
[<InlineData("2500", 12, "0.0015")>]
[<InlineData("25000", 30, "0.0050")>]
[<InlineData("50000", 36, "0.0050")>]
let ``Annual rate follows the balance tiers`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, CheckingCalculator.annualRate (decimal balance) tenure)

[<Theory>]
[<InlineData("0", 0, "0")>]
[<InlineData("3000", 0, "0.38")>]
[<InlineData("26000", 30, "10.83")>]
let ``Monthly interest is rounded to cents`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, CheckingCalculator.monthlyInterest (decimal balance) tenure)

[<Theory>]
[<InlineData("499", 23, "7.80")>]
[<InlineData("500", 20, "0.00")>]
[<InlineData("510", 1020, "25.00")>]
let ``Fee charges low balances and extra transactions up to the cap``
    (balance: string)
    transactions
    (expected: string)
    =
    Assert.Equal(decimal expected, CheckingCalculator.fee (decimal balance) transactions)

[<Fact>]
let ``Projection compounds interest less fees`` () =
    Assert.Equal(2503.72m, CheckingCalculator.project 2500m 12 0)

[<Fact>]
let ``Interest schedule has a line per month`` () =
    let schedule = CheckingCalculator.interestSchedule 25000m 3 23
    Assert.Equal(3, schedule.Length)
    Assert.Equal(5.21m, schedule[0])
    Assert.True(schedule[2] >= schedule[0])
