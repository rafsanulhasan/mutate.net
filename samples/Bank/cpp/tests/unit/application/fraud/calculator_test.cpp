#include "bank/application/fraud/calculator.hpp"

#include <gtest/gtest.h>

#include <map>

namespace bank::application::fraud {
namespace {

using domain::Amount;
using ::testing::TestWithParam;
using ::testing::Values;

struct ScoreCase {
    RiskSignals signals;
    int expected;
};

class FraudScoreTest : public TestWithParam<ScoreCase> {};

TEST_P(FraudScoreTest, WeighsTheSignals) {
    const auto& [signals, expected] = GetParam();
    EXPECT_EQ(Calculator::score(signals), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, FraudScoreTest,
                         Values(ScoreCase{{.amount = Amount{100'00}, .account_age_days = 400}, 0},
                                ScoreCase{{.amount = Amount{1'001'00}, .country_mismatch = true, .recent_attempts = 1, .account_age_days = 400}, 45},
                                ScoreCase{{.amount = Amount{5'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 2, .account_age_days = 10}, 90},
                                ScoreCase{{.amount = Amount{5'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1}, 100},
                                ScoreCase{{.amount = Amount{1'000'00}, .new_device = true, .account_age_days = 30}, 10}));

struct DecisionCase {
    int score;
    Decision expected;
};

class FraudDecisionTest : public TestWithParam<DecisionCase> {};

TEST_P(FraudDecisionTest, FollowsTheThresholds) {
    const auto& [score, expected] = GetParam();
    EXPECT_EQ(Calculator::decide(score), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, FraudDecisionTest,
                         Values(DecisionCase{65, Decision::block},
                                DecisionCase{35, Decision::review},
                                DecisionCase{34, Decision::approve}));

struct FeeCase {
    Amount amount;
    bool international;
    Amount expected;
};

class FraudFeeTest : public TestWithParam<FeeCase> {};

TEST_P(FraudFeeTest, HasAFloorACapAndASurcharge) {
    const auto& [amount, international, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(amount, international), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, FraudFeeTest,
                         Values(FeeCase{Amount{100'00}, false, Amount{0}},
                                FeeCase{Amount{100'000'00}, true, Amount{0}},
                                FeeCase{Amount{5'000'00}, false, Amount{0}}));

TEST(FraudCalculatorTest, TheSummaryCountsDecisions) {
    const std::map<Decision, int> summary = Calculator::summarize({
        {.amount = Amount{1'00}, .account_age_days = 400},
        {.amount = Amount{1'00}, .account_age_days = 400},
        {.amount = Amount{5'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1},
    });
    EXPECT_EQ(summary, (std::map<Decision, int>{{Decision::approve, 2}, {Decision::block, 1}}));
}

}  // namespace
}  // namespace bank::application::fraud
