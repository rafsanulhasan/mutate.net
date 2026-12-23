module Bank.Application.UnitTests.ForeignExchange.ForeignExchangeCalculatorTests

open Bank.Application
open Bank.Application.ForeignExchange
open Xunit

let private signals amount countryMismatch newDevice recentAttempts accountAgeDays =
    {
        Amount = amount
        CountryMismatch = countryMismatch
        NewDevice = newDevice
        RecentAttempts = recentAttempts
        AccountAgeDays = accountAgeDays
    }

[<Theory>]
[<InlineData("100", false, false, 0, 400, 0)>]
[<InlineData("5001", true, false, 1, 400, 45)>]
[<InlineData("20001", true, true, 2, 10, 90)>]
[<InlineData("20001", true, true, 9, 1, 100)>]
[<InlineData("5000", false, true, 0, 30, 10)>]
let ``Score weighs the signals`` (amount: string) mismatch newDevice attempts ageDays (expected: int) =
    Assert.Equal(
        expected,
        ForeignExchangeCalculator.score (signals (decimal amount) mismatch newDevice attempts ageDays)
    )

let decisions =
    TheoryData<int, Decision>(struct (80, Decision.Block), struct (45, Decision.Review), struct (44, Decision.Approve))

[<Theory; MemberData(nameof decisions)>]
let ``Decision follows the thresholds`` score expected =
    Assert.Equal(expected, ForeignExchangeCalculator.decide score)

[<Theory>]
[<InlineData("100", false, "1.00")>]
[<InlineData("100000", true, "75.00")>]
[<InlineData("5000", false, "20.00")>]
let ``Fee has a floor a cap and a surcharge`` (amount: string) international (expected: string) =
    Assert.Equal(decimal expected, ForeignExchangeCalculator.fee (decimal amount) international)

[<Fact>]
let ``Summary counts decisions`` () =
    let summary =
        ForeignExchangeCalculator.summarize
            [
                signals 1m false false 0 400
                signals 1m false false 0 400
                signals (20000m + 1m) true true 9 1
            ]

    Assert.Equal(2, summary[Decision.Approve])
    Assert.Equal(1, summary[Decision.Block])
    Assert.False(summary.ContainsKey Decision.Review)
