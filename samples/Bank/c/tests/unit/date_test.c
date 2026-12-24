#include "domain/date.h"

#include "check.h"

TEST(date_of_a_moment_is_its_day_in_utc)
{
    // 01:00 two hours east of UTC.
    Moment moment = date_start(date_new(2026, 6, 15)) + (1 - 2) * MILLISECONDS_PER_HOUR;
    CHECK_INT(date_of(moment), date_new(2026, 6, 14));

    // 23:00 on 31 December 1969.
    CHECK_INT(date_of(-MILLISECONDS_PER_HOUR), date_new(1970, 1, 1) - 1);
    CHECK_TEXT(date_text(MAX_DATE).text, "9999-12-31");
}

TEST(months_and_years_end_on_the_last_day)
{
    CHECK_TEXT(date_text(date_add_months(date_new(2026, 1, 31), 1)).text, "2026-02-28");
    CHECK_TEXT(date_text(date_add_months(date_new(2026, 6, 15), -13)).text, "2025-05-15");
    CHECK_TEXT(date_text(date_add_years(date_new(2024, 2, 29), 1)).text, "2025-02-28");
    CHECK_TEXT(date_text(date_add_years(date_new(2024, 2, 29), -4)).text, "2020-02-29");
}
