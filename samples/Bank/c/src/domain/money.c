#include "domain/money.h"

#include <stdio.h>
#include <string.h>

#include "domain/currencies.h"

static const int precise_places = 4;

static Status ensure_same_currency(Money left, Money right)
{
    if (strcmp(left.currency, right.currency) != 0) {
        return BANK_CURRENCY_MISMATCH;
    }

    return BANK_OK;
}

Money money_zero(const char *currency)
{
    return (Money){0, currency};
}

bool money_is_zero(Money money)
{
    return money.amount == 0;
}

bool money_is_negative(Money money)
{
    return money.amount < 0;
}

Status money_add(Money left, Money right, Money *result)
{
    Status status = ensure_same_currency(left, right);
    if (status == BANK_OK) {
        *result = (Money){left.amount + right.amount, left.currency};
    }

    return status;
}

Status money_subtract(Money left, Money right, Money *result)
{
    Status status = ensure_same_currency(left, right);
    if (status == BANK_OK) {
        *result = (Money){left.amount - right.amount, left.currency};
    }

    return status;
}

Status money_more_than(Money left, Money right, bool *result)
{
    Status status = ensure_same_currency(left, right);
    if (status == BANK_OK) {
        *result = left.amount > right.amount;
    }

    return status;
}

Status money_less_than(Money left, Money right, bool *result)
{
    Status status = ensure_same_currency(left, right);
    if (status == BANK_OK) {
        *result = left.amount < right.amount;
    }

    return status;
}

Status money_at_least(Money left, Money right, bool *result)
{
    bool less = false;
    Status status = money_less_than(left, right, &less);
    *result = status == BANK_OK && !less;
    return status;
}

Status money_at_most(Money left, Money right, bool *result)
{
    bool more = false;
    Status status = money_more_than(left, right, &more);
    *result = status == BANK_OK && !more;
    return status;
}

Money money_multiply(Money money, Rate factor)
{
    return (Money){div_round(money.amount * factor, RATE_SCALE), money.currency};
}

Money money_round(Money money)
{
    int64_t unit = power_of_ten(precise_places - decimal_places(money.currency));
    return (Money){div_round(money.amount, unit) * unit, money.currency};
}

Money money_negate(Money money)
{
    return (Money){-money.amount, money.currency};
}

Money money_absolute(Money money)
{
    if (money.amount < 0) {
        return money_negate(money);
    }

    return money;
}

ShortText money_text(Money money)
{
    int places = decimal_places(money.currency);
    int64_t shown = div_round_away(money.amount, power_of_ten(precise_places - places));
    ShortText result;
    snprintf(result.text, sizeof result.text, "%.35s %.3s", group_thousands(format_fixed(shown, places).text).text, money.currency);
    return result;
}
