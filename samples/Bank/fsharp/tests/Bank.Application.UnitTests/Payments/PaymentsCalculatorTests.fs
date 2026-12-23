module Bank.Application.UnitTests.Payments.PaymentsCalculatorTests

open Bank.Application
open Bank.Application.Payments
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
[<InlineData("2501", true, false, 1, 400, 45)>]
[<InlineData("10001", true, true, 2, 10, 90)>]
[<InlineData("10001", true, true, 9, 1, 100)>]
[<InlineData("2500", false, true, 0, 30, 10)>]
let ``Score weighs the signals`` (amount: string) mismatch newDevice attempts ageDays (expected: int) =
    Assert.Equal(expected, PaymentsCalculator.score (signals (decimal amount) mismatch newDevice attempts ageDays))

let decisions =
    TheoryData<int, Decision>(struct (70, Decision.Block), struct (40, Decision.Review), struct (39, Decision.Approve))

[<Theory; MemberData(nameof decisions)>]
let ``Decision follows the thresholds`` score expected =
    Assert.Equal(expected, PaymentsCalculator.decide score)

[<Theory>]
[<InlineData("100", false, "0.50")>]
[<InlineData("100000", true, "25.00")>]
[<InlineData("5000", false, "7.50")>]
let ``Fee has a floor a cap and a surcharge`` (amount: string) international (expected: string) =
    Assert.Equal(decimal expected, PaymentsCalculator.fee (decimal amount) international)

[<Fact>]
let ``Summary counts decisions`` () =
    let summary =
        PaymentsCalculator.summarize
            [
                signals 1m false false 0 400
                signals 1m false false 0 400
                signals (10000m + 1m) true true 9 1
            ]

    Assert.Equal(2, summary[Decision.Approve])
    Assert.Equal(1, summary[Decision.Block])
    Assert.False(summary.ContainsKey Decision.Review)
