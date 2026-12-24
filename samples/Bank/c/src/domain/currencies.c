#include "domain/currencies.h"

#include <string.h>

#define CURRENCY_COUNT 6

static const int default_places = 2;

static const char *const codes[CURRENCY_COUNT] = {"CHF", "EUR", "GBP", "JPY", "SEK", "USD"};
static const int places[CURRENCY_COUNT] = {2, 2, 2, 0, 2, 2};

// The index of a currency, or CURRENCY_COUNT for one the bank does not know.
static size_t find(const char *code)
{
    size_t i = 0;
    while (i < CURRENCY_COUNT && strcmp(codes[i], code) != 0) {
        i++;
    }

    return i;
}

bool is_supported_currency(const char *code)
{
    return find(code) < CURRENCY_COUNT;
}

int decimal_places(const char *code)
{
    size_t i = find(code);
    return i < CURRENCY_COUNT ? places[i] : default_places;
}

const char *const *currencies(size_t *count)
{
    *count = CURRENCY_COUNT;
    return codes;
}

Amount round_to_currency(int64_t cents, int64_t divisor, const char *currency)
{
    int64_t unit = power_of_ten(2 - decimal_places(currency));
    return div_round(cents, divisor * unit) * unit;
}
