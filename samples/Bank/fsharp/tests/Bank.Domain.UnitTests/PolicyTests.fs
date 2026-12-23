module Bank.Domain.UnitTests.PolicyTests

open System
open Bank.Domain
open Bank.Domain.Products
open Xunit

let private today = DateOnly(2026, 6, 15)

let private person birthYear country risk segment =
    {
        Id = Guid.NewGuid()
        Name = "P"
        DateOfBirth = DateOnly(birthYear, 1, 1)
        Country = country
        Risk = risk
        Segment = segment
        MonthlyIncome = 3000m
    }

let private retail birthYear country =
    person birthYear country RiskRating.Low Segment.Retail

[<Fact>]
let ``Savings eligibility`` () =
    Assert.True(SavingsPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(SavingsPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(SavingsPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(SavingsPolicy.isEligible (retail 2009 "NL") today)

let savingsTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 10000m, ProductTier.Gold),
        struct (Segment.Business, 10000m, ProductTier.Silver),
        struct (Segment.Retail, 2500m, ProductTier.Silver),
        struct (Segment.Retail, 2499m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof savingsTiers)>]
let ``Savings tiers`` segment amount expected =
    Assert.Equal(expected, SavingsPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``Checking eligibility`` () =
    Assert.True(CheckingPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(CheckingPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(CheckingPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(CheckingPolicy.isEligible (retail 2011 "NL") today)

let checkingTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 20000m, ProductTier.Gold),
        struct (Segment.Business, 20000m, ProductTier.Silver),
        struct (Segment.Retail, 5000m, ProductTier.Silver),
        struct (Segment.Retail, 4999m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof checkingTiers)>]
let ``Checking tiers`` segment amount expected =
    Assert.Equal(expected, CheckingPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``TermDeposit eligibility`` () =
    Assert.True(TermDepositPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(TermDepositPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(TermDepositPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(TermDepositPolicy.isEligible (retail 2009 "NL") today)

let termDepositTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 30000m, ProductTier.Gold),
        struct (Segment.Business, 30000m, ProductTier.Silver),
        struct (Segment.Retail, 7500m, ProductTier.Silver),
        struct (Segment.Retail, 7499m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof termDepositTiers)>]
let ``TermDeposit tiers`` segment amount expected =
    Assert.Equal(expected, TermDepositPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``Rewards eligibility`` () =
    Assert.True(RewardsPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(RewardsPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(RewardsPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(RewardsPolicy.isEligible (retail 2009 "NL") today)

let rewardsTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 40000m, ProductTier.Gold),
        struct (Segment.Business, 40000m, ProductTier.Silver),
        struct (Segment.Retail, 10000m, ProductTier.Silver),
        struct (Segment.Retail, 9999m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof rewardsTiers)>]
let ``Rewards tiers`` segment amount expected =
    Assert.Equal(expected, RewardsPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``Mortgage eligibility`` () =
    Assert.True(MortgagePolicy.isEligible (retail 1980 "NL") today)
    Assert.False(MortgagePolicy.isEligible (retail 1980 "PT") today)
    Assert.False(MortgagePolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(MortgagePolicy.isEligible (retail 2006 "NL") today)

let mortgageTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 10000m, ProductTier.Gold),
        struct (Segment.Business, 10000m, ProductTier.Silver),
        struct (Segment.Retail, 2500m, ProductTier.Silver),
        struct (Segment.Retail, 2499m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof mortgageTiers)>]
let ``Mortgage tiers`` segment amount expected =
    Assert.Equal(expected, MortgagePolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``PersonalLoan eligibility`` () =
    Assert.True(PersonalLoanPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(PersonalLoanPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(PersonalLoanPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(PersonalLoanPolicy.isEligible (retail 2009 "NL") today)

let personalLoanTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 20000m, ProductTier.Gold),
        struct (Segment.Business, 20000m, ProductTier.Silver),
        struct (Segment.Retail, 5000m, ProductTier.Silver),
        struct (Segment.Retail, 4999m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof personalLoanTiers)>]
let ``PersonalLoan tiers`` segment amount expected =
    Assert.Equal(expected, PersonalLoanPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``CarLoan eligibility`` () =
    Assert.True(CarLoanPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(CarLoanPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(CarLoanPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(CarLoanPolicy.isEligible (retail 2009 "NL") today)

let carLoanTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 30000m, ProductTier.Gold),
        struct (Segment.Business, 30000m, ProductTier.Silver),
        struct (Segment.Retail, 7500m, ProductTier.Silver),
        struct (Segment.Retail, 7499m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof carLoanTiers)>]
let ``CarLoan tiers`` segment amount expected =
    Assert.Equal(expected, CarLoanPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``CreditCard eligibility`` () =
    Assert.True(CreditCardPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(CreditCardPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(CreditCardPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(CreditCardPolicy.isEligible (retail 2009 "NL") today)

let creditCardTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 40000m, ProductTier.Gold),
        struct (Segment.Business, 40000m, ProductTier.Silver),
        struct (Segment.Retail, 10000m, ProductTier.Silver),
        struct (Segment.Retail, 9999m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof creditCardTiers)>]
let ``CreditCard tiers`` segment amount expected =
    Assert.Equal(expected, CreditCardPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``Payments eligibility`` () =
    Assert.True(PaymentsPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(PaymentsPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(PaymentsPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(PaymentsPolicy.isEligible (retail 2011 "NL") today)

let paymentsTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 10000m, ProductTier.Gold),
        struct (Segment.Business, 10000m, ProductTier.Silver),
        struct (Segment.Retail, 2500m, ProductTier.Silver),
        struct (Segment.Retail, 2499m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof paymentsTiers)>]
let ``Payments tiers`` segment amount expected =
    Assert.Equal(expected, PaymentsPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``Fraud eligibility`` () =
    Assert.True(FraudPolicy.isEligible (retail 1980 "NL") today)
    Assert.False(FraudPolicy.isEligible (retail 1980 "PT") today)
    Assert.False(FraudPolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)

let fraudTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 20000m, ProductTier.Gold),
        struct (Segment.Business, 20000m, ProductTier.Silver),
        struct (Segment.Retail, 5000m, ProductTier.Silver),
        struct (Segment.Retail, 4999m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof fraudTiers)>]
let ``Fraud tiers`` segment amount expected =
    Assert.Equal(expected, FraudPolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``ForeignExchange eligibility`` () =
    Assert.True(ForeignExchangePolicy.isEligible (retail 1980 "NL") today)
    Assert.False(ForeignExchangePolicy.isEligible (retail 1980 "PT") today)
    Assert.False(ForeignExchangePolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)
    Assert.False(ForeignExchangePolicy.isEligible (retail 2009 "NL") today)

let foreignExchangeTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 30000m, ProductTier.Gold),
        struct (Segment.Business, 30000m, ProductTier.Silver),
        struct (Segment.Retail, 7500m, ProductTier.Silver),
        struct (Segment.Retail, 7499m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof foreignExchangeTiers)>]
let ``ForeignExchange tiers`` segment amount expected =
    Assert.Equal(expected, ForeignExchangePolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)

[<Fact>]
let ``Compliance eligibility`` () =
    Assert.True(CompliancePolicy.isEligible (retail 1980 "NL") today)
    Assert.False(CompliancePolicy.isEligible (retail 1980 "PT") today)
    Assert.False(CompliancePolicy.isEligible (person 1980 "NL" RiskRating.Prohibited Segment.Retail) today)

let complianceTiers =
    TheoryData<Segment, decimal, ProductTier>(
        struct (Segment.Premier, 40000m, ProductTier.Gold),
        struct (Segment.Business, 40000m, ProductTier.Silver),
        struct (Segment.Retail, 10000m, ProductTier.Silver),
        struct (Segment.Retail, 9999m, ProductTier.Bronze)
    )

[<Theory; MemberData(nameof complianceTiers)>]
let ``Compliance tiers`` segment amount expected =
    Assert.Equal(expected, CompliancePolicy.tierFor (person 1980 "NL" RiskRating.Low segment) amount)
