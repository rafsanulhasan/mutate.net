namespace Bank.Application.PersonalLoan

open System
open Bank.Domain

type AmortizationLine =
    {
        Month: int
        Payment: decimal
        Interest: decimal
        Principal: decimal
        Remaining: decimal
    }

/// Pricing and affordability of the personal loan product.
module PersonalLoanCalculator =
    let BaseApr = 0.0690m
    let MinApr = 0.0450m
    let MaxApr = 0.1600m
    let MaxDebtRatio = 0.25m

    [<Literal>]
    let LongTermMonths = 60

    let apr risk months =
        let riskMargin =
            match risk with
            | RiskRating.Low -> 0m
            | RiskRating.Medium -> 0.015m
            | RiskRating.High -> 0.04m
            | RiskRating.Prohibited -> 0.08m

        let longTermMargin = if months > LongTermMonths then 0.005m else 0m
        Math.Clamp(BaseApr + riskMargin + longTermMargin, MinApr, MaxApr)

    let monthlyPayment principal months annualRate =
        if principal <= 0m || months <= 0 then
            0m
        elif annualRate = 0m then
            Math.Round(principal / decimal months, 2)
        else
            let rate = annualRate / 12m
            let mutable factor = 1m

            for _ in 1..months do
                factor <- factor * (1m + rate)

            Math.Round(principal * rate * factor / (factor - 1m), 2)

    let totalInterest principal months annualRate =
        monthlyPayment principal months annualRate * decimal months - principal

    let isAffordable payment monthlyIncome =
        monthlyIncome > 0m && payment / monthlyIncome <= MaxDebtRatio

    /// A line for each month; the last one pays whatever remains.
    let schedule principal months annualRate =
        let payment = monthlyPayment principal months annualRate

        let line remaining month =
            let interest = Math.Round(remaining * annualRate / 12m, 2)
            let part = if month = months then remaining else payment - interest

            {
                Month = month
                Payment = part + interest
                Interest = interest
                Principal = part
                Remaining = remaining - part
            },
            remaining - part

        [ 1..months ] |> List.mapFold line principal |> fst
