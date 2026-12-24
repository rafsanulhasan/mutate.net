#ifndef DOMAIN_CURRENCIES_H
#define DOMAIN_CURRENCIES_H

#include <stdbool.h>
#include <stddef.h>

#include "domain/amount.h"

// Room for a currency code.
#define CURRENCY_SIZE 4

// Whether the bank holds accounts in a currency.
bool is_supported_currency(const char *code);

// The number of decimals amounts in a currency are rounded to.
int decimal_places(const char *code);

// The supported currencies, in the order of their codes.
const char *const *currencies(size_t *count);

// Divides a number of cents by divisor and rounds half to even, to the places of the currency.
Amount round_to_currency(int64_t cents, int64_t divisor, const char *currency);

#endif
