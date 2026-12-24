#include "bank/domain/date.hpp"

#include <algorithm>
#include <format>

namespace bank::domain {
namespace {

std::chrono::year_month_day parts_of(Date date) {
    return std::chrono::year_month_day{date};
}

}  // namespace

int year_of(Date date) {
    return static_cast<int>(parts_of(date).year());
}

int month_of(Date date) {
    return static_cast<int>(static_cast<unsigned>(parts_of(date).month()));
}

int day_of(Date date) {
    return static_cast<int>(static_cast<unsigned>(parts_of(date).day()));
}

int months_between(Date from, Date to) {
    return (year_of(to) - year_of(from)) * 12 + month_of(to) - month_of(from);
}

Date add_months(Date date, int months) {
    const std::chrono::year_month_day parts = parts_of(date);
    const std::chrono::year_month month = parts.year() / parts.month() + std::chrono::months{months};
    const std::chrono::year_month_day last{month / std::chrono::last};
    return month / std::min(parts.day(), last.day());
}

Date add_years(Date date, int years) {
    return add_months(date, 12 * years);
}

std::string to_string(Date date) {
    return std::format("{:04}-{:02}-{:02}", year_of(date), month_of(date), day_of(date));
}

}  // namespace bank::domain
