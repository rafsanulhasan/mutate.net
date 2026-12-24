#include "bank/application/foreign_exchange/calculator.hpp"

#include <gtest/gtest.h>

#include <map>

namespace bank::application::foreign_exchange {
namespace {

using domain::Amount;
using ::testing::TestWithParam;
using ::testing::Values;

struct ScoreCase {
    RiskSignals signals;
    int expected;
};

class ForeignExchangeScoreTest : public TestWithParam<ScoreCase> {};

TEST_P(ForeignExchangeScoreTest, WeighsTheSignals) {
    const auto& [signals, expected] = GetParam();
    EXPECT_EQ(Calculator::score(signals), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, ForeignExchangeScoreTest,
                         Values(ScoreCase{{.amount = Amount{100'00}, .account_age_days = 400}, 0},
                                ScoreCase{{.amount = Amount{5'001'00}, .country_mismatch = true, .recent_attempts = 1, .account_age_days = 400}, 45},
                                ScoreCase{{.amount = Amount{20'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 2, .account_age_days = 10}, 90},
                                ScoreCase{{.amount = Amount{20'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1}, 100},
                                ScoreCase{{.amount = Amount{5'000'00}, .new_device = true, .account_age_days = 30}, 10}));

struct DecisionCase {
    int score;
    Decision expected;
};

class ForeignExchangeDecisionTest : public TestWithParam<DecisionCase> {};

TEST_P(ForeignExchangeDecisionTest, FollowsTheThresholds) {
    const auto& [score, expected] = GetParam();
    EXPECT_EQ(Calculator::decide(score), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, ForeignExchangeDecisionTest,
                         Values(DecisionCase{80, Decision::block},
                                DecisionCase{45, Decision::review},
                                DecisionCase{44, Decision::approve}));

struct FeeCase {
    Amount amount;
    bool international;
    Amount expected;
};

class ForeignExchangeFeeTest : public TestWithParam<FeeCase> {};

TEST_P(ForeignExchangeFeeTest, HasAFloorACapAndASurcharge) {
    const auto& [amount, international, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(amount, international), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, ForeignExchangeFeeTest,
                         Values(FeeCase{Amount{100'00}, false, Amount{1'00}},
                                FeeCase{Amount{100'000'00}, true, Amount{75'00}},
                                FeeCase{Amount{5'000'00}, false, Amount{20'00}}));

TEST(ForeignExchangeCalculatorTest, TheSummaryCountsDecisions) {
    const std::map<Decision, int> summary = Calculator::summarize({
        {.amount = Amount{1'00}, .account_age_days = 400},
        {.amount = Amount{1'00}, .account_age_days = 400},
        {.amount = Amount{20'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1},
    });
    EXPECT_EQ(summary, (std::map<Decision, int>{{Decision::approve, 2}, {Decision::block, 1}}));
}

}  // namespace
}  // namespace bank::application::foreign_exchange
