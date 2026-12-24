#include "domain/date.h"

#include <stdio.h>

// The days of 400 years, after which the calendar repeats, and the days from the year 0 to 1970.
static const int days_per_era = 146097;
static const int days_to_1970 = 719468;

// Years start on 1 March here, so that a leap day is the last day of its year.
Date date_new(int year, int month, int day)
{
    int march_year = month > 2 ? year : year - 1;
    int march_month = month > 2 ? month - 3 : month + 9;
    int day_of_year = (153 * march_month + 2) / 5 + day - 1;
    return march_year * 365 + march_year / 4 - march_year / 100 + march_year / 400 + day_of_year - days_to_1970;
}

Date date_of(Moment moment)
{
    int64_t days = moment / MILLISECONDS_PER_DAY;
    return (Date)(moment % MILLISECONDS_PER_DAY < 0 ? days - 1 : days);
}

Moment date_start(Date date)
{
    return date * MILLISECONDS_PER_DAY;
}

DateParts date_parts(Date date)
{
    int days = date + days_to_1970;
    int era = days / days_per_era;
    int day_of_era = days % days_per_era;
    int year_of_era = (day_of_era - day_of_era / 1460 + day_of_era / 36524 - day_of_era / 146096) / 365;
    int day_of_year = day_of_era - (year_of_era * 365 + year_of_era / 4 - year_of_era / 100);
    int march_month = (5 * day_of_year + 2) / 153;
    int month = march_month < 10 ? march_month + 3 : march_month - 9;
    int march_year = year_of_era + era * 400;
    return (DateParts){
        .year = month > 2 ? march_year : march_year + 1,
        .month = month,
        .day = day_of_year - (153 * march_month + 2) / 5 + 1,
    };
}

Date date_add_months(Date date, int months)
{
    DateParts parts = date_parts(date);
    int month = parts.year * 12 + parts.month - 1 + months;
    Date first = date_new(month / 12, month % 12 + 1, 1);
    Date next = date_new((month + 1) / 12, (month + 1) % 12 + 1, 1);
    Date moved = first + parts.day - 1;
    return moved < next ? moved : next - 1;
}

Date date_add_years(Date date, int years)
{
    return date_add_months(date, 12 * years);
}

ShortText date_text(Date date)
{
    DateParts parts = date_parts(date);
    ShortText result;
    snprintf(result.text, sizeof result.text, "%04d-%02d-%02d", parts.year, parts.month, parts.day);
    return result;
}
