#include <gmock/gmock.h>

#include <string>

#include "fixture.hpp"
#include "product.hpp"

// What the scoring products and the lenders refuse once they know the customer.

namespace bank::testing {
namespace {

using domain::Amount;
using domain::Customer;
using domain::Error;
using ::testing::ElementsAre;
using ::testing::TestWithParam;
using ::testing::Values;

struct ScoringCase {
    std::string code;
    Amount amount;
};

class LargeAmountJourney : public TestWithParam<ScoringCase> {};

TEST_P(LargeAmountJourney, FromANewCustomerAbroadIsBlocked) {
    const auto& [code, amount] = GetParam();
    Fixture fixture = Fixture::empty();
    const Customer customer = fixture.new_customer({.country = "BE"});
    EXPECT_THAT(product_for(code, fixture.bank)->open({customer.id, amount, 0, "EUR", ""}).errors(),
                ElementsAre(Error{"risk.blocked", "Blocked with a score of 80."}));
}

INSTANTIATE_TEST_SUITE_P(Products, LargeAmountJourney,
                         Values(ScoringCase{"PAY8", Amount{10'001'00}}, ScoringCase{"FRA5", Amount{5'001'00}},
                                ScoringCase{"FOR15", Amount{20'001'00}}, ScoringCase{"COM10", Amount{15'001'00}}));

class MediumAmountJourney : public TestWithParam<ScoringCase> {};

TEST_P(MediumAmountJourney, FromANewCustomerIsReviewedUnlessTheProductAllowsMore) {
    const auto& [code, amount] = GetParam();
    Fixture fixture = Fixture::empty();
    const Customer customer = fixture.new_customer();
    const auto contract = product_for(code, fixture.bank)->open({customer.id, amount, 0, "EUR", ""});
    EXPECT_EQ(contract.has_error("review.required"), code != "FOR15");
}

INSTANTIATE_TEST_SUITE_P(Products, MediumAmountJourney,
                         Values(ScoringCase{"PAY8", Amount{2'501'00}}, ScoringCase{"FRA5", Amount{1'001'00}},
                                ScoringCase{"FOR15", Amount{5'001'00}}, ScoringCase{"COM10", Amount{3'001'00}}));

struct LoanCase {
    std::string code;
    int term;
    std::string message;
};

class LoanJourney : public TestWithParam<LoanCase> {};

TEST_P(LoanJourney, ALoanMustFitTheIncome) {
    const auto& [code, term, message] = GetParam();
    Fixture fixture = Fixture::empty();
    const Customer customer = fixture.new_customer({.monthly_income = Amount{400'00}});
    EXPECT_THAT(product_for(code, fixture.bank)->open({customer.id, Amount{12'000'00}, term, "EUR", ""}).errors(),
                ElementsAre(Error{"loan.unaffordable", message}));
}

INSTANTIATE_TEST_SUITE_P(Products, LoanJourney,
                         Values(LoanCase{"MOR8", 60, "A payment of 217.76 is too high for the income."},
                                LoanCase{"PER12", 60, "A payment of 234.23 is too high for the income."},
                                LoanCase{"CAR7", 60, "A payment of 229.21 is too high for the income."},
                                LoanCase{"CRE10", 36, "A payment of 415.40 is too high for the income."}));

}  // namespace
}  // namespace bank::testing
