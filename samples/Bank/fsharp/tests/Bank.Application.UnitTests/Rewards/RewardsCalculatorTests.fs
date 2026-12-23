module Bank.Application.UnitTests.Rewards.RewardsCalculatorTests

open Bank.Application.Rewards
open Xunit

[<Theory>]
[<InlineData("999", 0, "0.0050")>]
[<InlineData("1000", 12, "0.0070")>]
[<InlineData("10000", 30, "0.0100")>]
[<InlineData("20000", 36, "0.0100")>]
let ``Annual rate follows the balance tiers`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, RewardsCalculator.annualRate (decimal balance) tenure)

[<Theory>]
[<InlineData("0", 0, "0")>]
[<InlineData("1500", 0, "0.88")>]
[<InlineData("11000", 30, "9.17")>]
let ``Monthly interest is rounded to cents`` (balance: string) tenure (expected: string) =
    Assert.Equal(decimal expected, RewardsCalculator.monthlyInterest (decimal balance) tenure)

[<Theory>]
[<InlineData("249", 13, "2.15")>]
[<InlineData("250", 10, "0.00")>]
[<InlineData("260", 1010, "6.00")>]
let ``Fee charges low balances and extra transactions up to the cap``
    (balance: string)
    transactions
    (expected: string)
    =
    Assert.Equal(decimal expected, RewardsCalculator.fee (decimal balance) transactions)

[<Fact>]
let ``Projection compounds interest less fees`` () =
    Assert.Equal(1007.03m, RewardsCalculator.project 1000m 12 0)

[<Fact>]
let ``Interest schedule has a line per month`` () =
    let schedule = RewardsCalculator.interestSchedule 10000m 3 23
    Assert.Equal(3, schedule.Length)
    Assert.Equal(7.08m, schedule[0])
    Assert.True(schedule[2] >= schedule[0])
