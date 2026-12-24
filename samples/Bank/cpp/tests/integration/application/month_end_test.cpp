#include <gmock/gmock.h>

#include <algorithm>
#include <stdexcept>

#include "fixture.hpp"

namespace bank::testing {
namespace {

using application::month_end::last_day_of;
using application::month_end::Report;
using domain::Amount;
using domain::make_date;

TEST(MonthEndTest, ProcessesEveryProduct) {
    Fixture fixture = Fixture::end_to_end();
    fixture.customer_with_every_product();
    const Report report = fixture.bank.month_end.run(last_day_of(2026, 6));
    EXPECT_EQ(report.products.size(), 12);
    EXPECT_GE(report.contracts(), 12);
    EXPECT_GT(report.total_credited(), Amount{0});
    EXPECT_GT(report.total_charged(), Amount{0});
    EXPECT_TRUE(report.largest().has_value());
    EXPECT_TRUE(std::ranges::is_sorted(report.products, {}, &application::MonthEndResult::product));
}

TEST(MonthEndTest, IsRefusedMidMonth) {
    Fixture fixture = Fixture::end_to_end();
    EXPECT_THROW(fixture.bank.month_end.run(make_date(2026, 6, 15)), std::invalid_argument);
}

struct LastDayCase {
    int year;
    unsigned month;
    unsigned day;
};

class LastDayTest : public ::testing::TestWithParam<LastDayCase> {};

TEST_P(LastDayTest, IsFound) {
    const auto& [year, month, day] = GetParam();
    EXPECT_EQ(domain::to_string(last_day_of(year, month)), domain::to_string(make_date(year, month, day)));
}

INSTANTIATE_TEST_SUITE_P(MonthEnd, LastDayTest,
                         ::testing::Values(LastDayCase{2026, 2, 28}, LastDayCase{2028, 2, 29}, LastDayCase{2026, 12, 31}));

}  // namespace
}  // namespace bank::testing
