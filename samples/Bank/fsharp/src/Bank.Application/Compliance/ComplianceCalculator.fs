/// Risk scoring and charges of the compliance product.
module Bank.Application.Compliance.ComplianceCalculator

open System
open Bank.Application

let HighAmount = 15000m
let MediumAmount = 3000m
let FeeRate = 0.0010m
let MinimumFee = 0.00m
let MaximumFee = 10.00m
let InternationalSurcharge = 1.00m

[<Literal>]
let ReviewAt = 30

[<Literal>]
let BlockAt = 60

let score (signals: RiskSignals) =
    let amountPoints =
        if signals.Amount > HighAmount then 30
        elif signals.Amount > MediumAmount then 15
        else 0

    let countryPoints = if signals.CountryMismatch then 25 else 0
    let devicePoints = if signals.NewDevice then 10 else 0
    let attemptPoints = min (signals.RecentAttempts * 5) 20
    let agePoints = if signals.AccountAgeDays < 30 then 15 else 0
    Math.Clamp(amountPoints + countryPoints + devicePoints + attemptPoints + agePoints, 0, 100)

let decide score =
    if score >= BlockAt then Decision.Block
    elif score >= ReviewAt then Decision.Review
    else Decision.Approve

let fee amount international =
    let charge = max MinimumFee (Math.Round(amount * FeeRate, 2))
    let surcharge = if international then InternationalSurcharge else 0m
    min (charge + surcharge) MaximumFee

/// How many of the signals lead to each decision.
let summarize (batch: RiskSignals list) =
    batch |> List.countBy (score >> decide) |> Map.ofList
