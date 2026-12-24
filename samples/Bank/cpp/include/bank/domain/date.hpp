#pragma once

#include <chrono>
#include <string>

namespace bank::domain {

/// A day without a time.
using Date = std::chrono::sys_days;

/// A moment, in UTC.
using Moment = std::chrono::sys_time<std::chrono::milliseconds>;

constexpr Date make_date(int year, unsigned month, unsigned day) {
    return std::chrono::year{year} / std::chrono::month{month} / std::chrono::day{day};
}

/// The last day of year 9999.
inline constexpr Date max_date = make_date(9999, 12, 31);

/// The day of a moment.
constexpr Date date_of(Moment moment) {
    return std::chrono::floor<std::chrono::days>(moment);
}

int year_of(Date date);

/// The month of a date, 1 to 12.
int month_of(Date date);

/// The day of the month, 1 to 31.
int day_of(Date date);

/// The full months between the months of two dates, whatever their days.
int months_between(Date from, Date to);

/// Moves by months; a day the month does not have becomes its last day.
Date add_months(Date date, int months);

/// Moves by years; 29 February becomes the 28th in a year without it.
Date add_years(Date date, int years);

/// Writes 2026-06-15.
std::string to_string(Date date);

}  // namespace bank::domain
