#include "bank/application/car_loan/calculator.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace bank::application::car_loan {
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

class CarLoanAprTest : public TestWithParam<AprCase> {};

TEST_P(CarLoanAprTest, AddsRiskAndLongTermMarginsWithinBounds) {
    const auto& [risk, months, expected] = GetParam();
    EXPECT_EQ(Calculator::apr(risk, months), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, CarLoanAprTest,
                         Values(AprCase{RiskRating::low, 12, Rate{55'000}},
                                AprCase{RiskRating::medium, 49, Rate{75'000}},
                                AprCase{RiskRating::high, 48, Rate{95'000}},
                                AprCase{RiskRating::prohibited, 60, Rate{120'000}}));

struct PaymentCase {
    Amount principal;
    int months;
    Rate rate;
    Amount expected;
};

class CarLoanPaymentTest : public TestWithParam<PaymentCase> {};

TEST_P(CarLoanPaymentTest, AmortizesThePrincipal) {
    const auto& [principal, months, rate, expected] = GetParam();
    const Amount payment = Calculator::monthly_payment(principal, months, rate);
    EXPECT_LE((payment - expected).abs(), Amount{2}) << to_string(payment);
}

INSTANTIATE_TEST_SUITE_P(Calculator, CarLoanPaymentTest,
                         Values(PaymentCase{Amount{10'000'00}, 12, Rate{50'000}, Amount{856'07}},
                                PaymentCase{Amount{250'000'00}, 240, Rate{40'000}, Amount{1'514'95}},
                                PaymentCase{Amount{5'000'00}, 36, Rate{120'000}, Amount{166'07}}));

TEST(CarLoanCalculatorTest, AZeroRateSplitsThePrincipalEvenly) {
    EXPECT_EQ(Calculator::monthly_payment(Amount{1'200'00}, 12, Rate{0}), Amount{100'00});
}

TEST(CarLoanCalculatorTest, ThereIsNothingToPayWithoutPrincipalOrTerm) {
    EXPECT_EQ(Calculator::monthly_payment(Amount{0}, 12, Rate{50'000}), Amount{0});
    EXPECT_EQ(Calculator::monthly_payment(Amount{1'000'00}, 0, Rate{50'000}), Amount{0});
}

struct IncomeCase {
    Amount payment;
    Amount income;
    bool expected;
};

class CarLoanAffordabilityTest : public TestWithParam<IncomeCase> {};

TEST_P(CarLoanAffordabilityTest, ComparesThePaymentWithIncome) {
    const auto& [payment, income, expected] = GetParam();
    EXPECT_EQ(Calculator::is_affordable(payment, income), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, CarLoanAffordabilityTest,
                         Values(IncomeCase{Amount{100'00}, Amount{4'000'00}, true},
                                IncomeCase{Amount{800'01}, Amount{4'000'00}, false}));

TEST(CarLoanCalculatorTest, TheSchedulePaysOffTheLoan) {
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
}  // namespace bank::application::car_loan
