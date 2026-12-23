/// Who may hold a foreign exchange product, and on which terms.
module Bank.Domain.Products.ForeignExchangePolicy

open Bank.Domain

let private allowedCountries = Set [ "NL"; "BE"; "DE"; "FR" ]

[<Literal>]
let MinAge = 18

[<Literal>]
let MaxAge = 120

let isEligible (customer: Customer) today =
    let age = customer.AgeOn today

    if age < MinAge || age > MaxAge then false
    elif customer.Risk = RiskRating.Prohibited then false
    else allowedCountries.Contains customer.Country

let tierFor (customer: Customer) amount =
    match customer.Segment with
    | Segment.Premier when amount >= 30000m -> ProductTier.Gold
    | Segment.Premier -> ProductTier.Silver
    | Segment.Business ->
        if amount >= 60000m then
            ProductTier.Gold
        else
            ProductTier.Silver
    | Segment.Retail ->
        if amount >= 7500m then
            ProductTier.Silver
        else
            ProductTier.Bronze

let tierDiscount tier =
    match tier with
    | ProductTier.Gold -> 0.0100m
    | ProductTier.Silver -> 0.0050m
    | ProductTier.Bronze -> 0m

let needsManualReview (customer: Customer) amount =
    customer.Risk = RiskRating.High
    || (customer.Risk = RiskRating.Medium && amount > 90000m)
