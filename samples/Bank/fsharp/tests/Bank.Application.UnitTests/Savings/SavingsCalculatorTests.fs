module Bank.Application.UnitTests.Savings.SavingsCalculatorTests

open Bank.Application.Savings
open Xunit

[<Theory>]
[<InlineData("4999", 0, "0.0150")>]
[<InlineData("5000", 12, "0.0190")>]
[<InlineData("50000", 30, "0.0265")>]
[<InlineData("100000", 36, "0.0265")>]
let ``Annual rate follows the balance tiers`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, SavingsCalculator.annualRate (decimal balance) tenure)

[<Theory>]
[<InlineData("0", 0, "0")>]
[<InlineData("5500", 0, "8.71")>]
[<InlineData("51000", 30, "112.62")>]
let ``Monthly interest is rounded to cents`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, SavingsCalculator.monthlyInterest (decimal balance) tenure)

[<Theory>]
[<InlineData("999", 8, "4.75")>]
[<InlineData("1000", 5, "0.00")>]
[<InlineData("1010", 1005, "15.00")>]
let ``Fee charges low balances and extra transactions up to the cap``
    (balance: string)
    transactions
    (expected: string)
    =
    Assert.Equal(decimal expected, SavingsCalculator.fee (decimal balance) transactions)

[<Fact>]
let ``Projection compounds interest less fees`` () =
    Assert.Equal(5095.83m, SavingsCalculator.project 5000m 12 0)

[<Fact>]
let ``Interest schedule has a line per month`` () =
    let schedule = SavingsCalculator.interestSchedule 50000m 3 23
    Assert.Equal(3, schedule.Length)
    Assert.Equal(100.00m, schedule[0])
    Assert.True(schedule[2] >= schedule[0])
