module Bank.PropertyTests.PolicyProperties

open System
open Bank.Domain
open Bank.Domain.Products
open FsCheck
open FsCheck.FSharp
open FsCheck.Xunit

type private Policy =
    {
        Name: string
        IsEligible: Customer -> DateOnly -> bool
        TierFor: Customer -> decimal -> ProductTier
        TierDiscount: ProductTier -> decimal
        NeedsManualReview: Customer -> decimal -> bool
    }

let private policies =
    [
        {
            Name = "Savings"
            IsEligible = SavingsPolicy.isEligible
            TierFor = SavingsPolicy.tierFor
            TierDiscount = SavingsPolicy.tierDiscount
            NeedsManualReview = SavingsPolicy.needsManualReview
        }
        {
            Name = "Checking"
            IsEligible = CheckingPolicy.isEligible
            TierFor = CheckingPolicy.tierFor
            TierDiscount = CheckingPolicy.tierDiscount
            NeedsManualReview = CheckingPolicy.needsManualReview
        }
        {
            Name = "Term deposit"
            IsEligible = TermDepositPolicy.isEligible
            TierFor = TermDepositPolicy.tierFor
            TierDiscount = TermDepositPolicy.tierDiscount
            NeedsManualReview = TermDepositPolicy.needsManualReview
        }
        {
            Name = "Rewards"
            IsEligible = RewardsPolicy.isEligible
            TierFor = RewardsPolicy.tierFor
            TierDiscount = RewardsPolicy.tierDiscount
            NeedsManualReview = RewardsPolicy.needsManualReview
        }
        {
            Name = "Mortgage"
            IsEligible = MortgagePolicy.isEligible
            TierFor = MortgagePolicy.tierFor
            TierDiscount = MortgagePolicy.tierDiscount
            NeedsManualReview = MortgagePolicy.needsManualReview
        }
        {
            Name = "Personal loan"
            IsEligible = PersonalLoanPolicy.isEligible
            TierFor = PersonalLoanPolicy.tierFor
            TierDiscount = PersonalLoanPolicy.tierDiscount
            NeedsManualReview = PersonalLoanPolicy.needsManualReview
        }
        {
            Name = "Car loan"
            IsEligible = CarLoanPolicy.isEligible
            TierFor = CarLoanPolicy.tierFor
            TierDiscount = CarLoanPolicy.tierDiscount
            NeedsManualReview = CarLoanPolicy.needsManualReview
        }
        {
            Name = "Credit card"
            IsEligible = CreditCardPolicy.isEligible
            TierFor = CreditCardPolicy.tierFor
            TierDiscount = CreditCardPolicy.tierDiscount
            NeedsManualReview = CreditCardPolicy.needsManualReview
        }
        {
            Name = "Payments"
            IsEligible = PaymentsPolicy.isEligible
            TierFor = PaymentsPolicy.tierFor
            TierDiscount = PaymentsPolicy.tierDiscount
            NeedsManualReview = PaymentsPolicy.needsManualReview
        }
        {
            Name = "Fraud"
            IsEligible = FraudPolicy.isEligible
            TierFor = FraudPolicy.tierFor
            TierDiscount = FraudPolicy.tierDiscount
            NeedsManualReview = FraudPolicy.needsManualReview
        }
        {
            Name = "Foreign exchange"
            IsEligible = ForeignExchangePolicy.isEligible
            TierFor = ForeignExchangePolicy.tierFor
            TierDiscount = ForeignExchangePolicy.tierDiscount
            NeedsManualReview = ForeignExchangePolicy.needsManualReview
        }
        {
            Name = "Compliance"
            IsEligible = CompliancePolicy.isEligible
            TierFor = CompliancePolicy.tierFor
            TierDiscount = CompliancePolicy.tierDiscount
            NeedsManualReview = CompliancePolicy.needsManualReview
        }
    ]

/// The names of the products that break a law; a property holds when there are none.
let private exceptions law =
    policies
    |> List.filter (not << law)
    |> List.map _.Name
    |> fun names -> names.IsEmpty |> Prop.label (String.concat ", " names)

let private customers =
    gen {
        let! birthYear = Gen.choose (1900, 2026)
        let! country = Gen.elements [ "NL"; "BE"; "DE"; "FR"; "LU"; "IT"; "ES"; "PT" ]

        let! risk =
            Gen.elements [ RiskRating.Low; RiskRating.Medium; RiskRating.High; RiskRating.Prohibited ]

        let! segment = Gen.elements [ Segment.Retail; Segment.Premier; Segment.Business ]

        return
            {
                Id = Guid.Empty
                Name = "P"
                DateOfBirth = DateOnly(birthYear, 1, 1)
                Country = country
                Risk = risk
                Segment = segment
                MonthlyIncome = 3000m
            }
    }

/// Two amounts, the smaller one first.
let private amounts =
    Gen.choose (1, 200_000)
    |> Gen.two
    |> Gen.map (fun (a, b) -> decimal (min a b), decimal (max a b))

[<Property>]
let ``A larger amount never lowers the tier or avoids a review`` () =
    Prop.forAll (Gen.zip customers amounts |> Arb.fromGen) (fun (customer, (smaller, larger)) ->
        exceptions (fun policy ->
            policy.TierFor customer smaller <= policy.TierFor customer larger
            && policy.NeedsManualReview customer smaller
               <= policy.NeedsManualReview customer larger))

[<Property>]
let ``Retail customers never get a better tier than premier or business customers`` () =
    Prop.forAll (Gen.zip customers amounts |> Arb.fromGen) (fun (customer, (amount, _)) ->
        exceptions (fun policy ->
            let tierIn segment =
                policy.TierFor { customer with Segment = segment } amount

            tierIn Segment.Retail <= tierIn Segment.Business
            && tierIn Segment.Business <= tierIn Segment.Premier))

[<Property>]
let ``A better tier has a larger discount`` () =
    exceptions (fun policy ->
        policy.TierDiscount ProductTier.Bronze < policy.TierDiscount ProductTier.Silver
        && policy.TierDiscount ProductTier.Silver < policy.TierDiscount ProductTier.Gold)

[<Property>]
let ``A higher risk never makes a customer welcome or avoids a review`` () =
    let cases = Gen.zip customers amounts |> Arb.fromGen
    let today = DateOnly(2026, 6, 15)

    Prop.forAll cases (fun (customer, (amount, _)) ->
        let lowRisk = { customer with Risk = RiskRating.Low }

        exceptions (fun policy ->
            policy.IsEligible customer today <= policy.IsEligible lowRisk today
            && policy.NeedsManualReview lowRisk amount
               <= policy.NeedsManualReview customer amount
            && not (
                policy.IsEligible
                    { customer with
                        Risk = RiskRating.Prohibited
                    }
                    today
            )))
