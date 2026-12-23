module Bank.Application.UnitTests.Compliance.ComplianceCalculatorTests

open Bank.Application
open Bank.Application.Compliance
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
[<InlineData("3001", true, false, 1, 400, 45)>]
[<InlineData("15001", true, true, 2, 10, 90)>]
[<InlineData("15001", true, true, 9, 1, 100)>]
[<InlineData("3000", false, true, 0, 30, 10)>]
let ``Score weighs the signals`` (amount: string) mismatch newDevice attempts ageDays (expected: int) =
    Assert.Equal(expected, ComplianceCalculator.score (signals (decimal amount) mismatch newDevice attempts ageDays))

let decisions =
    TheoryData<int, Decision>(struct (60, Decision.Block), struct (30, Decision.Review), struct (29, Decision.Approve))

[<Theory; MemberData(nameof decisions)>]
let ``Decision follows the thresholds`` score expected =
    Assert.Equal(expected, ComplianceCalculator.decide score)

[<Theory>]
[<InlineData("100", false, "0.10")>]
[<InlineData("100000", true, "10.00")>]
[<InlineData("5000", false, "5.00")>]
let ``Fee has a floor a cap and a surcharge`` (amount: string) international (expected: string) =
    Assert.Equal(decimal expected, ComplianceCalculator.fee (decimal amount) international)

[<Fact>]
let ``Summary counts decisions`` () =
    let summary =
        ComplianceCalculator.summarize
            [
                signals 1m false false 0 400
                signals 1m false false 0 400
                signals (15000m + 1m) true true 9 1
            ]

    Assert.Equal(2, summary[Decision.Approve])
    Assert.Equal(1, summary[Decision.Block])
    Assert.False(summary.ContainsKey Decision.Review)
