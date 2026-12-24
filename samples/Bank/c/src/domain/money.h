#ifndef DOMAIN_MONEY_H
#define DOMAIN_MONEY_H

#include <stdbool.h>
#include <stdint.h>

#include "domain/amount.h"
#include "domain/status.h"

// An amount in ten-thousandths, as a SQL money column holds it: enough for an amount not yet rounded to its currency.
// 23450 is 2.345.
typedef int64_t Precise;

// An amount in one currency. The code is not copied.
typedef struct {
    Precise amount;
    const char *currency;
} Money;

// Nothing, in a currency.
Money money_zero(const char *currency);

bool money_is_zero(Money money);

bool money_is_negative(Money money);

// These fail with BANK_CURRENCY_MISMATCH for amounts in different currencies.
Status money_add(Money left, Money right, Money *result);
Status money_subtract(Money left, Money right, Money *result);
Status money_more_than(Money left, Money right, bool *result);
Status money_less_than(Money left, Money right, bool *result);
Status money_at_least(Money left, Money right, bool *result);
Status money_at_most(Money left, Money right, bool *result);

// Multiplies by a rate, to the nearest ten-thousandth.
Money money_multiply(Money money, Rate factor);

// Rounds half to even, to the places of the currency.
Money money_round(Money money);

// Turns the sign around.
Money money_negate(Money money);

// The money without its sign.
Money money_absolute(Money money);

// Writes "1,234.50 EUR".
ShortText money_text(Money money);

#endif
