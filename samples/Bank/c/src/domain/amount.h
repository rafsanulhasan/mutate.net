#ifndef DOMAIN_AMOUNT_H
#define DOMAIN_AMOUNT_H

#include <stdint.h>

#include "support/text.h"

// Money in cents, whatever the currency: 123450 is 1,234.50.
typedef int64_t Amount;

// A fraction in millionths, for interest, fees and exchange: 39000 is 3.90 %.
typedef int64_t Rate;

// An amount of whole units, so that WHOLE(5000) is 5,000.00.
#define WHOLE(units) ((Amount)(units) * 100)

// A rate of 1, or 100 %.
#define RATE_SCALE 1000000

// Divides by a positive number and rounds half to even.
int64_t div_round(int64_t dividend, int64_t divisor);

// Divides by a positive number and rounds half away from zero, as amounts are shown.
int64_t div_round_away(int64_t dividend, int64_t divisor);

int64_t smallest_of(int64_t left, int64_t right);

int64_t largest_of(int64_t left, int64_t right);

// The amount without its sign.
Amount amount_absolute(Amount amount);

// Writes 1234.50.
ShortText amount_text(Amount amount);

// Writes 1,234.50.
ShortText amount_grouped(Amount amount);

// Writes 39000 as "3.90 %", rounded half away from zero.
ShortText rate_percent(Rate rate);

// Writes a whole number of units of 10^-places.
ShortText format_fixed(int64_t value, int places);

// Puts a comma between thousands.
ShortText group_thousands(const char *number);

int64_t power_of_ten(int exponent);

#endif
