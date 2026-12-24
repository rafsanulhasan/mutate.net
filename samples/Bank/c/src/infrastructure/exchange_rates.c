#include <string.h>

#include "application/ports.h"

// What one unit of a currency is worth in euro.
typedef struct {
    const char *currency;
    Rate rate;
} EuroRate;

static const EuroRate to_euro[] = {{"USD", 920000}, {"GBP", 1170000}, {"CHF", 1050000}, {"SEK", 87000}, {"JPY", 6100}};

// The rate of a currency, or 0 for one without.
static Rate find(const char *currency)
{
    for (size_t i = 0; i < sizeof to_euro / sizeof to_euro[0]; i++) {
        if (strcmp(to_euro[i].currency, currency) == 0) {
            return to_euro[i].rate;
        }
    }

    return 0;
}

bool exchange_rate(const char *from, const char *to, Rate *rate)
{
    if (strcmp(from, to) == 0) {
        *rate = RATE_SCALE;
        return true;
    }

    Rate from_rate = find(from);
    Rate to_rate = find(to);
    if (strcmp(to, "EUR") == 0 && from_rate != 0) {
        *rate = from_rate;
        return true;
    }

    if (strcmp(from, "EUR") == 0 && to_rate != 0) {
        *rate = div_round((int64_t)RATE_SCALE * RATE_SCALE, to_rate);
        return true;
    }

    if (from_rate != 0 && to_rate != 0) {
        *rate = div_round(from_rate * RATE_SCALE, to_rate);
        return true;
    }

    return false;
}
