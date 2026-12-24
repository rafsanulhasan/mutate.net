#include "bank/domain/amount.hpp"

#include <gtest/gtest.h>

#include <cstdint>
#include <string>

namespace bank::domain {
namespace {

using ::testing::TestWithParam;
using ::testing::Values;

struct DivisionCase {
    std::int64_t dividend;
    std::int64_t divisor;
    std::int64_t expected;
};

class DivRoundTest : public TestWithParam<DivisionCase> {};

TEST_P(DivRoundTest, RoundsHalfToEven) {
    const auto& [dividend, divisor, expected] = GetParam();
    EXPECT_EQ(div_round(dividend, divisor), expected);
}

INSTANTIATE_TEST_SUITE_P(Amount, DivRoundTest,
                         Values(DivisionCase{0, 7, 0}, DivisionCase{12, 4, 3}, DivisionCase{7, 3, 2}, DivisionCase{8, 3, 3},
                                DivisionCase{5, 2, 2}, DivisionCase{7, 2, 4}, DivisionCase{-5, 2, -2}, DivisionCase{-7, 2, -4},
                                DivisionCase{-7, 3, -2}, DivisionCase{-8, 3, -3}));

struct AmountTextCase {
    Amount amount;
    std::string text;
    std::string grouped;
};

class AmountTextTest : public TestWithParam<AmountTextCase> {};

TEST_P(AmountTextTest, IsWrittenPlainAndGrouped) {
    const auto& [amount, text, grouped] = GetParam();
    EXPECT_EQ(to_string(amount), text);
    EXPECT_EQ(to_grouped(amount), grouped);
}

INSTANTIATE_TEST_SUITE_P(Amount, AmountTextTest,
                         Values(AmountTextCase{Amount{0}, "0.00", "0.00"},
                                AmountTextCase{Amount{5}, "0.05", "0.05"},
                                AmountTextCase{Amount{-5}, "-0.05", "-0.05"},
                                AmountTextCase{Amount{999'99}, "999.99", "999.99"},
                                AmountTextCase{Amount{1'000'00}, "1000.00", "1,000.00"},
                                AmountTextCase{Amount{-100'000'00}, "-100000.00", "-100,000.00"},
                                AmountTextCase{Amount{1'234'567'89}, "1234567.89", "1,234,567.89"}));

struct PercentCase {
    Rate rate;
    std::string expected;
};

class PercentTest : public TestWithParam<PercentCase> {};

TEST_P(PercentTest, RoundsHalfAwayFromZero) {
    const auto& [rate, expected] = GetParam();
    EXPECT_EQ(to_percent(rate), expected);
}

INSTANTIATE_TEST_SUITE_P(Amount, PercentTest,
                         Values(PercentCase{Rate{42'500}, "4.25 %"}, PercentCase{Rate{16'250}, "1.63 %"},
                                PercentCase{Rate{20'250}, "2.03 %"}, PercentCase{Rate{-16'250}, "-1.63 %"},
                                PercentCase{Rate{rate_scale}, "100.00 %"}));

}  // namespace
}  // namespace bank::domain
