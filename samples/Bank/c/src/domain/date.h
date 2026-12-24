#ifndef DOMAIN_DATE_H
#define DOMAIN_DATE_H

#include <stdint.h>

#include "support/text.h"

// A moment, in milliseconds since the start of 1970, in UTC.
typedef int64_t Moment;

// A day without a time, counted from 1 January 1970, so days compare and subtract as numbers.
typedef int Date;

typedef struct {
    int year;
    int month;
    int day;
} DateParts;

#define MILLISECONDS_PER_HOUR (INT64_C(60) * 60 * 1000)
#define MILLISECONDS_PER_DAY (24 * MILLISECONDS_PER_HOUR)

// The last day of year 9999.
#define MAX_DATE 2932896

// Makes a date from its parts, in the Gregorian calendar from year 1 on.
Date date_new(int year, int month, int day);

// The day of a moment, in UTC.
Date date_of(Moment moment);

// The start of the day, in UTC.
Moment date_start(Date date);

DateParts date_parts(Date date);

// Moves by months; a day the month does not have becomes its last day.
Date date_add_months(Date date, int months);

// Moves by years; 29 February becomes the 28th in a year without it.
Date date_add_years(Date date, int years);

// Writes 2026-06-15.
ShortText date_text(Date date);

#endif
