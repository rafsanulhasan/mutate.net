#include <gtest/gtest.h>

#include <string>

#include "bank/domain/products/car_loan_policy.hpp"
#include "bank/domain/products/checking_policy.hpp"
#include "bank/domain/products/compliance_policy.hpp"
#include "bank/domain/products/credit_card_policy.hpp"
#include "bank/domain/products/foreign_exchange_policy.hpp"
#include "bank/domain/products/fraud_policy.hpp"
#include "bank/domain/products/mortgage_policy.hpp"
#include "bank/domain/products/payments_policy.hpp"
#include "bank/domain/products/personal_loan_policy.hpp"
#include "bank/domain/products/rewards_policy.hpp"
#include "bank/domain/products/savings_policy.hpp"
#include "bank/domain/products/term_deposit_policy.hpp"

namespace bank::domain::products {
namespace {

using ::testing::TestWithParam;
using ::testing::Values;

struct EligibilityCase {
    int birth_year;
    std::string country;
    RiskRating risk;
    bool expected;
};

struct TierCase {
    Segment segment;
    Amount amount;
    ProductTier expected;
};

Customer person(int birth_year, const std::string& country, RiskRating risk, Segment segment) {
    return {Uuid::random(), "P", make_date(birth_year, 1, 1), country, risk, segment, Amount{3'000'00}};
}

template <class Policy>
void expect_eligibility(const EligibilityCase& c) {
    const Customer customer = person(c.birth_year, c.country, c.risk, Segment::retail);
    EXPECT_EQ(Policy::is_eligible(customer, make_date(2026, 6, 15)), c.expected);
}

template <class Policy>
void expect_tier(const TierCase& c) {
    EXPECT_EQ(Policy::tier_for(person(1980, "NL", RiskRating::low, c.segment), c.amount), c.expected);
}

class SavingsEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(SavingsEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<SavingsPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, SavingsEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class SavingsTierTest : public TestWithParam<TierCase> {};

TEST_P(SavingsTierTest, FollowsSegmentAndAmount) {
    expect_tier<SavingsPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, SavingsTierTest,
                         Values(TierCase{Segment::premier, Amount{10'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{10'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{2'500'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{2'499'00}, ProductTier::bronze}));

class CheckingEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(CheckingEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<CheckingPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, CheckingEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2011, "NL", RiskRating::low, false}));

class CheckingTierTest : public TestWithParam<TierCase> {};

TEST_P(CheckingTierTest, FollowsSegmentAndAmount) {
    expect_tier<CheckingPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, CheckingTierTest,
                         Values(TierCase{Segment::premier, Amount{20'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{20'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{5'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{4'999'00}, ProductTier::bronze}));

class TermDepositEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(TermDepositEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<TermDepositPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, TermDepositEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class TermDepositTierTest : public TestWithParam<TierCase> {};

TEST_P(TermDepositTierTest, FollowsSegmentAndAmount) {
    expect_tier<TermDepositPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, TermDepositTierTest,
                         Values(TierCase{Segment::premier, Amount{30'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{30'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{7'500'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{7'499'00}, ProductTier::bronze}));

class RewardsEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(RewardsEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<RewardsPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, RewardsEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class RewardsTierTest : public TestWithParam<TierCase> {};

TEST_P(RewardsTierTest, FollowsSegmentAndAmount) {
    expect_tier<RewardsPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, RewardsTierTest,
                         Values(TierCase{Segment::premier, Amount{40'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{40'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{10'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{9'999'00}, ProductTier::bronze}));

class MortgageEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(MortgageEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<MortgagePolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, MortgageEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2006, "NL", RiskRating::low, false}));

class MortgageTierTest : public TestWithParam<TierCase> {};

TEST_P(MortgageTierTest, FollowsSegmentAndAmount) {
    expect_tier<MortgagePolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, MortgageTierTest,
                         Values(TierCase{Segment::premier, Amount{10'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{10'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{2'500'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{2'499'00}, ProductTier::bronze}));

class PersonalLoanEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(PersonalLoanEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<PersonalLoanPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, PersonalLoanEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class PersonalLoanTierTest : public TestWithParam<TierCase> {};

TEST_P(PersonalLoanTierTest, FollowsSegmentAndAmount) {
    expect_tier<PersonalLoanPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, PersonalLoanTierTest,
                         Values(TierCase{Segment::premier, Amount{20'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{20'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{5'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{4'999'00}, ProductTier::bronze}));

class CarLoanEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(CarLoanEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<CarLoanPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, CarLoanEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class CarLoanTierTest : public TestWithParam<TierCase> {};

TEST_P(CarLoanTierTest, FollowsSegmentAndAmount) {
    expect_tier<CarLoanPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, CarLoanTierTest,
                         Values(TierCase{Segment::premier, Amount{30'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{30'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{7'500'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{7'499'00}, ProductTier::bronze}));

class CreditCardEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(CreditCardEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<CreditCardPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, CreditCardEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class CreditCardTierTest : public TestWithParam<TierCase> {};

TEST_P(CreditCardTierTest, FollowsSegmentAndAmount) {
    expect_tier<CreditCardPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, CreditCardTierTest,
                         Values(TierCase{Segment::premier, Amount{40'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{40'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{10'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{9'999'00}, ProductTier::bronze}));

class PaymentsEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(PaymentsEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<PaymentsPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, PaymentsEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2011, "NL", RiskRating::low, false}));

class PaymentsTierTest : public TestWithParam<TierCase> {};

TEST_P(PaymentsTierTest, FollowsSegmentAndAmount) {
    expect_tier<PaymentsPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, PaymentsTierTest,
                         Values(TierCase{Segment::premier, Amount{10'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{10'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{2'500'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{2'499'00}, ProductTier::bronze}));

class FraudEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(FraudEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<FraudPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, FraudEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false}));

class FraudTierTest : public TestWithParam<TierCase> {};

TEST_P(FraudTierTest, FollowsSegmentAndAmount) {
    expect_tier<FraudPolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, FraudTierTest,
                         Values(TierCase{Segment::premier, Amount{20'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{20'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{5'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{4'999'00}, ProductTier::bronze}));

class ForeignExchangeEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(ForeignExchangeEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<ForeignExchangePolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, ForeignExchangeEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false},
                                EligibilityCase{2009, "NL", RiskRating::low, false}));

class ForeignExchangeTierTest : public TestWithParam<TierCase> {};

TEST_P(ForeignExchangeTierTest, FollowsSegmentAndAmount) {
    expect_tier<ForeignExchangePolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, ForeignExchangeTierTest,
                         Values(TierCase{Segment::premier, Amount{30'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{30'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{7'500'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{7'499'00}, ProductTier::bronze}));

class ComplianceEligibilityTest : public TestWithParam<EligibilityCase> {};

TEST_P(ComplianceEligibilityTest, FollowsAgeCountryAndRisk) {
    expect_eligibility<CompliancePolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, ComplianceEligibilityTest,
                         Values(EligibilityCase{1980, "NL", RiskRating::low, true},
                                EligibilityCase{1980, "PT", RiskRating::low, false},
                                EligibilityCase{1980, "NL", RiskRating::prohibited, false}));

class ComplianceTierTest : public TestWithParam<TierCase> {};

TEST_P(ComplianceTierTest, FollowsSegmentAndAmount) {
    expect_tier<CompliancePolicy>(GetParam());
}

INSTANTIATE_TEST_SUITE_P(Policy, ComplianceTierTest,
                         Values(TierCase{Segment::premier, Amount{40'000'00}, ProductTier::gold},
                                TierCase{Segment::business, Amount{40'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{10'000'00}, ProductTier::silver},
                                TierCase{Segment::retail, Amount{9'999'00}, ProductTier::bronze}));

}  // namespace
}  // namespace bank::domain::products
