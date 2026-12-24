#include "bank/application/payments/calculator.hpp"

#include <gtest/gtest.h>

#include <map>

namespace bank::application::payments {
namespace {

using domain::Amount;
using ::testing::TestWithParam;
using ::testing::Values;

struct ScoreCase {
    RiskSignals signals;
    int expected;
};

class PaymentsScoreTest : public TestWithParam<ScoreCase> {};

TEST_P(PaymentsScoreTest, WeighsTheSignals) {
    const auto& [signals, expected] = GetParam();
    EXPECT_EQ(Calculator::score(signals), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, PaymentsScoreTest,
                         Values(ScoreCase{{.amount = Amount{100'00}, .account_age_days = 400}, 0},
                                ScoreCase{{.amount = Amount{2'501'00}, .country_mismatch = true, .recent_attempts = 1, .account_age_days = 400}, 45},
                                ScoreCase{{.amount = Amount{10'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 2, .account_age_days = 10}, 90},
                                ScoreCase{{.amount = Amount{10'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1}, 100},
                                ScoreCase{{.amount = Amount{2'500'00}, .new_device = true, .account_age_days = 30}, 10}));

struct DecisionCase {
    int score;
    Decision expected;
};

class PaymentsDecisionTest : public TestWithParam<DecisionCase> {};

TEST_P(PaymentsDecisionTest, FollowsTheThresholds) {
    const auto& [score, expected] = GetParam();
    EXPECT_EQ(Calculator::decide(score), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, PaymentsDecisionTest,
                         Values(DecisionCase{70, Decision::block},
                                DecisionCase{40, Decision::review},
                                DecisionCase{39, Decision::approve}));

struct FeeCase {
    Amount amount;
    bool international;
    Amount expected;
};

class PaymentsFeeTest : public TestWithParam<FeeCase> {};

TEST_P(PaymentsFeeTest, HasAFloorACapAndASurcharge) {
    const auto& [amount, international, expected] = GetParam();
    EXPECT_EQ(Calculator::fee(amount, international), expected);
}

INSTANTIATE_TEST_SUITE_P(Calculator, PaymentsFeeTest,
                         Values(FeeCase{Amount{100'00}, false, Amount{50}},
                                FeeCase{Amount{100'000'00}, true, Amount{25'00}},
                                FeeCase{Amount{5'000'00}, false, Amount{7'50}}));

TEST(PaymentsCalculatorTest, TheSummaryCountsDecisions) {
    const std::map<Decision, int> summary = Calculator::summarize({
        {.amount = Amount{1'00}, .account_age_days = 400},
        {.amount = Amount{1'00}, .account_age_days = 400},
        {.amount = Amount{10'001'00}, .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1},
    });
    EXPECT_EQ(summary, (std::map<Decision, int>{{Decision::approve, 2}, {Decision::block, 1}}));
}

}  // namespace
}  // namespace bank::application::payments
