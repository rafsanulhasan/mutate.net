#include "bank/application/savings/calculator.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace bank::application::savings {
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

class SavingsRateTest : public TestWithParam<RateCase> {};

TEST_P(SavingsRateTest, FollowsTheBalanceTiers) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::annual_rate(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, SavingsRateTest,
                         Values(RateCase{Amount{4'999'00}, 0, Rate{15'000}},
                                RateCase{Amount{5'000'00}, 12, Rate{19'000}},
                                RateCase{Amount{50'000'00}, 30, Rate{26'500}},
                                RateCase{Amount{100'000'00}, 36, Rate{26'500}}));

struct InterestCase {
    Amount balance;
    int tenure;
    Amount expected;
};

class SavingsInterestTest : public TestWithParam<InterestCase> {};

TEST_P(SavingsInterestTest, IsRoundedToCents) {
    const auto& [balance, tenure, expected] = GetParam();
    EXPECT_EQ(Calculator::monthly_interest(balance, tenure), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, SavingsInterestTest,
                         Values(InterestCase{Amount{0}, 0, Amount{0}},
                                InterestCase{Amount{5'500'00}, 0, Amount{8'71}},
                                InterestCase{Amount{51'000'00}, 30, Amount{112'62}}));

struct FeeCase {
    Amount balance;
    int transactions;
    Amount expected;
};

class SavingsFeeTest : public TestWithParam<FeeCase> {};

TEST_P(SavingsFeeTest, ChargesLowBalancesAndExtraTransactionsUpToTheCap) {
    const auto& [balance, transactions, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(balance, transactions), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, SavingsFeeTest,
                         Values(FeeCase{Amount{999'00}, 8, Amount{4'75}},
                                FeeCase{Amount{1'000'00}, 5, Amount{0}},
                                FeeCase{Amount{1'010'00}, 1005, Amount{15'00}}));

TEST(SavingsCalculatorTest, TheProjectionCompoundsInterestLessFees) {
    EXPECT_EQ(Calculator::project(Amount{5'000'00}, 12, 0), Amount{5'095'83});
}

TEST(SavingsCalculatorTest, TheInterestScheduleHasALinePerMonth) {
    const std::vector<Amount> schedule = Calculator::interest_schedule(Amount{50'000'00}, 3, 23);
    ASSERT_EQ(schedule.size(), 3);
    EXPECT_EQ(schedule[0], Amount{100'00});
    EXPECT_GE(schedule[2], schedule[0]);
}

}  // namespace
}  // namespace bank::application::savings
