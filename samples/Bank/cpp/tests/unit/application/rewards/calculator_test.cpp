#include "bank/application/rewards/calculator.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace bank::application::rewards {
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

class RewardsRateTest : public TestWithParam<RateCase> {};

TEST_P(RewardsRateTest, FollowsTheBalanceTiers) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::annual_rate(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, RewardsRateTest,
                         Values(RateCase{Amount{999'00}, 0, Rate{5'000}},
                                RateCase{Amount{1'000'00}, 12, Rate{7'000}},
                                RateCase{Amount{10'000'00}, 30, Rate{10'000}},
                                RateCase{Amount{20'000'00}, 36, Rate{10'000}}));

struct InterestCase {
    Amount balance;
    int tenure;
    Amount expected;
};

class RewardsInterestTest : public TestWithParam<InterestCase> {};

TEST_P(RewardsInterestTest, IsRoundedToCents) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::monthly_interest(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, RewardsInterestTest,
                         Values(InterestCase{Amount{0}, 0, Amount{0}},
                                InterestCase{Amount{1'500'00}, 0, Amount{88}},
                                InterestCase{Amount{11'000'00}, 30, Amount{9'17}}));

struct FeeCase {
    Amount balance;
    int transactions;
    Amount expected;
};

class RewardsFeeTest : public TestWithParam<FeeCase> {};

TEST_P(RewardsFeeTest, ChargesLowBalancesAndExtraTransactionsUpToTheCap) {
    const auto& [balance, transactions, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(balance, transactions), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, RewardsFeeTest,
                         Values(FeeCase{Amount{249'00}, 13, Amount{2'15}},
                                FeeCase{Amount{250'00}, 10, Amount{0}},
                                FeeCase{Amount{260'00}, 1010, Amount{6'00}}));

TEST(RewardsCalculatorTest, TheProjectionCompoundsInterestLessFees) {
    EXPECT_EQ(Calculator::project(Amount{1'000'00}, 12, 0), Amount{1'007'03});
}

TEST(RewardsCalculatorTest, TheInterestScheduleHasALinePerMonth) {
    const std::vector<Amount> schedule = Calculator::interest_schedule(Amount{10'000'00}, 3, 23);
    ASSERT_EQ(schedule.size(), 3);
    EXPECT_EQ(schedule[0], Amount{7'08});
    EXPECT_GE(schedule[2], schedule[0]);
}

}  // namespace
}  // namespace bank::application::rewards
