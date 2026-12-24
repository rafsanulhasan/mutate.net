#include "bank/application/personal_loan/calculator.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace bank::application::personal_loan {
namespace {

using domain::Amount;
using domain::Rate;
using domain::RiskRating;
using ::testing::TestWithParam;
using ::testing::Values;

struct AprCase {
    RiskRating risk;
    int months;
    Rate expected;
};

class PersonalLoanAprTest : public TestWithParam<AprCase> {};

TEST_P(PersonalLoanAprTest, AddsRiskAndLongTermMarginsWithinBounds) {
    const auto& [risk, months, expected] = GetParam();
    EXPECT_EQ(Calculator::apr(risk, months), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, PersonalLoanAprTest,
                         Values(AprCase{RiskRating::low, 12, Rate{69'000}},
                                AprCase{RiskRating::medium, 61, Rate{89'000}},
                                AprCase{RiskRating::high, 60, Rate{109'000}},
                                AprCase{RiskRating::prohibited, 72, Rate{154'000}}));

struct PaymentCase {
    Amount principal;
    int months;
    Rate rate;
    Amount expected;
};

class PersonalLoanPaymentTest : public TestWithParam<PaymentCase> {};

TEST_P(PersonalLoanPaymentTest, AmortizesThePrincipal) {
    const auto& [principal, months, rate, expected] = GetParam();
    const Amount payment = Calculator::monthly_payment(principal, months, rate);
    EXPECT_LE((payment - expected).abs(), Amount{2}) << to_string(payment);
}

INSTANTIATE_TEST_SUITE_P(Calculator, PersonalLoanPaymentTest,
                         Values(PaymentCase{Amount{10'000'00}, 12, Rate{50'000}, Amount{856'07}},
                                PaymentCase{Amount{250'000'00}, 240, Rate{40'000}, Amount{1'514'95}},
                                PaymentCase{Amount{5'000'00}, 36, Rate{120'000}, Amount{166'07}}));

TEST(PersonalLoanCalculatorTest, AZeroRateSplitsThePrincipalEvenly) {
    EXPECT_EQ(Calculator::monthly_payment(Amount{1'200'00}, 12, Rate{0}), Amount{100'00});
}

TEST(PersonalLoanCalculatorTest, ThereIsNothingToPayWithoutPrincipalOrTerm) {
    EXPECT_EQ(Calculator::monthly_payment(Amount{0}, 12, Rate{50'000}), Amount{0});
    EXPECT_EQ(Calculator::monthly_payment(Amount{1'000'00}, 0, Rate{50'000}), Amount{0});
}

struct IncomeCase {
    Amount payment;
    Amount income;
    bool expected;
};

class PersonalLoanAffordabilityTest : public TestWithParam<IncomeCase> {};

TEST_P(PersonalLoanAffordabilityTest, ComparesThePaymentWithIncome) {
    const auto& [payment, income, expected] = GetParam();
    EXPECT_EQ(Calculator::is_affordable(payment, income), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, PersonalLoanAffordabilityTest,
                         Values(IncomeCase{Amount{100'00}, Amount{4'000'00}, true},
                                IncomeCase{Amount{1'000'01}, Amount{4'000'00}, false}));

TEST(PersonalLoanCalculatorTest, TheSchedulePaysOffTheLoan) {
    const std::vector<AmortizationLine> lines = Calculator::schedule(Amount{6'000'00}, 24, Rate{60'000});
    ASSERT_EQ(lines.size(), 24);
    EXPECT_EQ(lines.back().remaining, Amount{0});
    EXPECT_EQ(lines.front().interest, Amount{30'00});

    Amount principal;
    for (const AmortizationLine& line : lines) {
        principal += line.principal;
    }

    EXPECT_EQ(principal, Amount{6'000'00});
}

}  // namespace
}  // namespace bank::application::personal_loan
