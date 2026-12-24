#include "bank/application/checking/calculator.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace bank::application::checking {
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

class CheckingRateTest : public TestWithParam<RateCase> {};

TEST_P(CheckingRateTest, FollowsTheBalanceTiers) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::annual_rate(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, CheckingRateTest,
                         Values(RateCase{Amount{2'499'00}, 0, Rate{1'000}},
                                RateCase{Amount{2'500'00}, 12, Rate{1'500}},
                                RateCase{Amount{25'000'00}, 30, Rate{5'000}},
                                RateCase{Amount{50'000'00}, 36, Rate{5'000}}));

struct InterestCase {
    Amount balance;
    int tenure;
    Amount expected;
};

class CheckingInterestTest : public TestWithParam<InterestCase> {};

TEST_P(CheckingInterestTest, IsRoundedToCents) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::monthly_interest(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, CheckingInterestTest,
                         Values(InterestCase{Amount{0}, 0, Amount{0}},
                                InterestCase{Amount{3'000'00}, 0, Amount{38}},
                                InterestCase{Amount{26'000'00}, 30, Amount{10'83}}));

struct FeeCase {
    Amount balance;
    int transactions;
    Amount expected;
};

class CheckingFeeTest : public TestWithParam<FeeCase> {};

TEST_P(CheckingFeeTest, ChargesLowBalancesAndExtraTransactionsUpToTheCap) {
    const auto& [balance, transactions, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(balance, transactions), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, CheckingFeeTest,
                         Values(FeeCase{Amount{499'00}, 23, Amount{7'80}},
                                FeeCase{Amount{500'00}, 20, Amount{0}},
                                FeeCase{Amount{510'00}, 1020, Amount{25'00}}));

TEST(CheckingCalculatorTest, TheProjectionCompoundsInterestLessFees) {
    EXPECT_EQ(Calculator::project(Amount{2'500'00}, 12, 0), Amount{2'503'72});
}

TEST(CheckingCalculatorTest, TheInterestScheduleHasALinePerMonth) {
    const std::vector<Amount> schedule = Calculator::interest_schedule(Amount{25'000'00}, 3, 23);
    ASSERT_EQ(schedule.size(), 3);
    EXPECT_EQ(schedule[0], Amount{5'21});
    EXPECT_GE(schedule[2], schedule[0]);
}

}  // namespace
}  // namespace bank::application::checking
