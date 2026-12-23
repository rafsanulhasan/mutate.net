/// Who may hold a compliance product, and on which terms.
module Bank.Domain.Products.CompliancePolicy

open Bank.Domain

let private allowedCountries = Set [ "NL"; "BE"; "DE"; "FR"; "LU" ]

[<Literal>]
let MinAge = 0

[<Literal>]
let MaxAge = 150

let isEligible (customer: Customer) today =
    let age = customer.AgeOn today

    if age < MinAge || age > MaxAge then false
    elif customer.Risk = RiskRating.Prohibited then false
    else allowedCountries.Contains customer.Country

let tierFor (customer: Customer) amount =
    match customer.Segment with
    | Segment.Premier when amount >= 40000m -> ProductTier.Gold
    | Segment.Premier -> ProductTier.Silver
    | Segment.Business ->
        if amount >= 80000m then
            ProductTier.Gold
        else
            ProductTier.Silver
    | Segment.Retail ->
        if amount >= 10000m then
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
    || (customer.Risk = RiskRating.Medium && amount > 120000m)
