module Bank.Application.UnitTests.TermDeposit.TermDepositCalculatorTests

open Bank.Application.TermDeposit
open Xunit

[<Theory>]
[<InlineData("9999", 0, "0.0250")>]
[<InlineData("10000", 12, "0.0275")>]
[<InlineData("100000", 30, "0.0325")>]
[<InlineData("200000", 36, "0.0325")>]
let ``Annual rate follows the balance tiers`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, TermDepositCalculator.annualRate (decimal balance) tenure)

[<Theory>]
[<InlineData("0", 0, "0")>]
[<InlineData("10500", 0, "24.06")>]
[<InlineData("101000", 30, "273.54")>]
let ``Monthly interest is rounded to cents`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, TermDepositCalculator.monthlyInterest (decimal balance) tenure)

[<Theory>]
[<InlineData("-1", 3, "15.00")>]
[<InlineData("0", 0, "0.00")>]
[<InlineData("10", 1000, "50.00")>]
let ``Fee charges low balances and extra transactions up to the cap``
    (balance: string)
    transactions
    (expected: string)
    =
    Assert.Equal(decimal expected, TermDepositCalculator.fee (decimal balance) transactions)

[<Fact>]
let ``Projection compounds interest less fees`` () =
    Assert.Equal(10278.49m, TermDepositCalculator.project 10000m 12 0)

[<Fact>]
let ``Interest schedule has a line per month`` () =
    let schedule = TermDepositCalculator.interestSchedule 100000m 3 23
    Assert.Equal(3, schedule.Length)
    Assert.Equal(250.00m, schedule[0])
    Assert.True(schedule[2] >= schedule[0])
