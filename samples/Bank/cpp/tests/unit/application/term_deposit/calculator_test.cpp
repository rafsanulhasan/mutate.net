#include "bank/application/term_deposit/calculator.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace bank::application::term_deposit {
namespace {

using domain::Amount;
using domain::Rate;
using ::testing::TestWithParam;
using ::testing::Values;

struct RateCase {
    Amount balance;
    int tenure;
    Rate expected;
};

class TermDepositRateTest : public TestWithParam<RateCase> {};

TEST_P(TermDepositRateTest, FollowsTheBalanceTiers) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::annual_rate(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, TermDepositRateTest,
                         Values(RateCase{Amount{9'999'00}, 0, Rate{25'000}},
                                RateCase{Amount{10'000'00}, 12, Rate{27'500}},
                                RateCase{Amount{100'000'00}, 30, Rate{32'500}},
                                RateCase{Amount{200'000'00}, 36, Rate{32'500}}));

struct InterestCase {
    Amount balance;
    int tenure;
    Amount expected;
};

class TermDepositInterestTest : public TestWithParam<InterestCase> {};

TEST_P(TermDepositInterestTest, IsRoundedToCents) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::monthly_interest(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, TermDepositInterestTest,
                         Values(InterestCase{Amount{0}, 0, Amount{0}},
                                InterestCase{Amount{10'500'00}, 0, Amount{24'06}},
                                InterestCase{Amount{101'000'00}, 30, Amount{273'54}}));

struct FeeCase {
    Amount balance;
    int transactions;
    Amount expected;
};

class TermDepositFeeTest : public TestWithParam<FeeCase> {};

TEST_P(TermDepositFeeTest, ChargesLowBalancesAndExtraTransactionsUpToTheCap) {
    const auto& [balance, transactions, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(balance, transactions), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, TermDepositFeeTest,
                         Values(FeeCase{Amount{-1'00}, 3, Amount{15'00}},
                                FeeCase{Amount{0}, 0, Amount{0}},
                                FeeCase{Amount{10'00}, 1000, Amount{50'00}}));

TEST(TermDepositCalculatorTest, TheProjectionCompoundsInterestLessFees) {
    EXPECT_EQ(Calculator::project(Amount{10'000'00}, 12, 0), Amount{10'278'49});
}

TEST(TermDepositCalculatorTest, TheInterestScheduleHasALinePerMonth) {
    const std::vector<Amount> schedule = Calculator::interest_schedule(Amount{100'000'00}, 3, 23);
    ASSERT_EQ(schedule.size(), 3);
    EXPECT_EQ(schedule[0], Amount{250'00});
    EXPECT_GE(schedule[2], schedule[0]);
}

}  // namespace
}  // namespace bank::application::term_deposit
