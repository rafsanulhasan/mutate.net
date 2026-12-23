/// Interest and fees of the term deposit product.
module Bank.Application.TermDeposit.TermDepositCalculator

open System

let BaseRate = 0.0250m
let RateCap = 0.0400m
let MonthlyFee = 0.00m
let MinimumBalance = 0m
let PerTransactionFee = 5.00m
let FeeCap = 50.00m

[<Literal>]
let FreeTransactions = 0

let annualRate balance tenureMonths =
    let balanceBonus =
        if balance >= 100000m then 0.0050m
        elif balance >= 10000m then 0.0025m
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
