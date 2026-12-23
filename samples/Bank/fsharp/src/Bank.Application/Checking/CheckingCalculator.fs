/// Interest and fees of the checking product.
module Bank.Application.Checking.CheckingCalculator

open System

let BaseRate = 0.0010m
let RateCap = 0.0050m
let MonthlyFee = 7.50m
let MinimumBalance = 500m
let PerTransactionFee = 0.10m
let FeeCap = 25.00m

[<Literal>]
let FreeTransactions = 20

let annualRate balance tenureMonths =
    let balanceBonus =
        if balance >= 25000m then 0.0015m
        elif balance >= 2500m then 0.0005m
        else 0m

    let loyaltyBonus = if tenureMonths > 24 then 0.0025m else 0m
    min (BaseRate + balanceBonus + loyaltyBonus) RateCap

let monthlyInterest balance tenureMonths =
    if balance <= 0m then
        0m
    else
        Math.Round(balance * annualRate balance tenureMonths / 12m, 2)

let fee balance transactions =
    let monthlyFee = if balance < MinimumBalance then MonthlyFee else 0m
    let extra = max 0 (transactions - FreeTransactions)
    min (monthlyFee + decimal extra * PerTransactionFee) FeeCap

let project balance months tenureMonths =
    let afterMonth projected month =
        projected + monthlyInterest projected (tenureMonths + month) - fee projected 0

    let projected = List.fold afterMonth balance [ 0 .. months - 1 ]
    Math.Round(projected, 2)

let interestSchedule balance months tenureMonths =
    List.init months (fun month -> monthlyInterest balance (tenureMonths + month))
