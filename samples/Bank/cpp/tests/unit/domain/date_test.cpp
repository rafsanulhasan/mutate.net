#include "bank/domain/date.hpp"

#include <gtest/gtest.h>

#include <chrono>

namespace bank::domain {
namespace {

using std::chrono::days;
using std::chrono::hours;
using ::testing::TestWithParam;
using ::testing::Values;

TEST(DateTest, TheDateOfAMomentIsItsDayInUtc) {
    EXPECT_EQ(date_of(make_date(2026, 6, 14) + hours{23}), make_date(2026, 6, 14));
    EXPECT_EQ(date_of(make_date(1969, 12, 31) + hours{23}), make_date(1970, 1, 1) - days{1});
    EXPECT_EQ(to_string(max_date), "9999-12-31");
}

struct MoveCase {
    Date moved;
    Date expected;
};

class DateMoveTest : public TestWithParam<MoveCase> {};

TEST_P(DateMoveTest, EndsOnTheLastDay) {
    const auto& [moved, expected] = GetParam();
    EXPECT_EQ(to_string(moved), to_string(expected));
}

INSTANTIATE_TEST_SUITE_P(Date, DateMoveTest,
                         Values(MoveCase{add_months(make_date(2026, 1, 31), 1), make_date(2026, 2, 28)},
                                MoveCase{add_months(make_date(2026, 6, 15), -13), make_date(2025, 5, 15)},
                                MoveCase{add_years(make_date(2024, 2, 29), 1), make_date(2025, 2, 28)},
                                MoveCase{add_years(make_date(2024, 2, 29), -4), make_date(2020, 2, 29)}));

}  // namespace
}  // namespace bank::domain
