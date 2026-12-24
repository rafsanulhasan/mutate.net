#include "domain/amount.h"

#include <inttypes.h>
#include <stdio.h>
#include <string.h>

int64_t div_round(int64_t dividend, int64_t divisor)
{
    int64_t quotient = dividend / divisor;
    int64_t rest = dividend % divisor;
    if (rest < 0) {
        quotient--;
        rest += divisor;
    }

    if (2 * rest > divisor || (2 * rest == divisor && quotient % 2 != 0)) {
        quotient++;
    }

    return quotient;
}

int64_t div_round_away(int64_t dividend, int64_t divisor)
{
    if (dividend < 0) {
        return -div_round_away(-dividend, divisor);
    }

    return (dividend + divisor / 2) / divisor;
}

int64_t smallest_of(int64_t left, int64_t right)
{
    return left < right ? left : right;
}

int64_t largest_of(int64_t left, int64_t right)
{
    return left > right ? left : right;
}

Amount amount_absolute(Amount amount)
{
    if (amount < 0) {
        return -amount;
    }

    return amount;
}

ShortText amount_text(Amount amount)
{
    return format_fixed(amount, 2);
}

ShortText amount_grouped(Amount amount)
{
    return group_thousands(amount_text(amount).text);
}

ShortText rate_percent(Rate rate)
{
    ShortText result = format_fixed(div_round_away(rate, RATE_SCALE / 10000), 2);
    strcat(result.text, " %");
    return result;
}

ShortText format_fixed(int64_t value, int places)
{
    const char *sign = "";
    if (value < 0) {
        sign = "-";
        value = -value;
    }

    ShortText result;
    if (places == 0) {
        snprintf(result.text, sizeof result.text, "%s%" PRId64, sign, value);
        return result;
    }

    int64_t unit = power_of_ten(places);
    snprintf(result.text, sizeof result.text, "%s%" PRId64 ".%0*" PRId64, sign, value / unit, places, value % unit);
    return result;
}

ShortText group_thousands(const char *number)
{
    ShortText result;
    char *next = result.text;
    if (*number == '-') {
        *next++ = *number++;
    }

    size_t whole = strcspn(number, ".");
    for (size_t i = 0; i < whole; i++) {
        if (i > 0 && (whole - i) % 3 == 0) {
            *next++ = ',';
        }

        *next++ = number[i];
    }

    strcpy(next, number + whole);
    return result;
}

int64_t power_of_ten(int exponent)
{
    int64_t power = 1;
    for (int i = 0; i < exponent; i++) {
        power *= 10;
    }

    return power;
}
