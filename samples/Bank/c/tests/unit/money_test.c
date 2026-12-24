#include "domain/money.h"

#include "check.h"
#include "domain/currencies.h"

static Money eur(Precise amount)
{
    return (Money){amount, "EUR"};
}

TEST(money_adding)
{
    static const struct {
        Precise a;
        Precise b;
        Precise sum;
    } cases[] = {{102500, 47500, 150000}, {-30000, 30000, 0}, {1000, 2000, 3000}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Money sum;
        REQUIRE(money_add(eur(cases[i].a), eur(cases[i].b), &sum) == BANK_OK);
        CHECK_INT(sum.amount, cases[i].sum);
        CHECK_TEXT(sum.currency, "EUR");
    }
}

TEST(money_currencies_do_not_mix)
{
    Money usd = {10000, "USD"};
    Money sum;
    bool more;
    CHECK_INT(money_add(eur(10000), usd, &sum), BANK_CURRENCY_MISMATCH);
    CHECK_INT(money_more_than(eur(10000), usd, &more), BANK_CURRENCY_MISMATCH);
}

TEST(money_comparisons)
{
    Money one = eur(10000);
    Money two = eur(20000);
    bool holds;
    CHECK(money_more_than(two, one, &holds) == BANK_OK && holds);
    CHECK(money_less_than(one, two, &holds) == BANK_OK && holds);
    CHECK(money_at_most(one, eur(10000), &holds) == BANK_OK && holds);
    CHECK(money_at_least(two, one, &holds) == BANK_OK && holds);
    CHECK(money_at_least(one, two, &holds) == BANK_OK && !holds);

    Money difference;
    REQUIRE(money_subtract(one, two, &difference) == BANK_OK);
    CHECK_INT(difference.amount, -10000);
    CHECK(money_is_negative(difference));
    CHECK_INT(money_absolute(difference).amount, 10000);
}

TEST(money_rounding_follows_the_currency)
{
    CHECK_INT(money_round(eur(23450)).amount, 23400);
    CHECK_INT(money_round(eur(23550)).amount, 23600);
    CHECK_INT(money_round((Money){1235000, "JPY"}).amount, 1240000);
}

TEST(money_as_text)
{
    CHECK_TEXT(money_text(eur(12345000)).text, "1,234.50 EUR");
}

TEST(currency_table)
{
    size_t count;
    CHECK(is_supported_currency("CHF"));
    CHECK(!is_supported_currency("XYZ"));
    CHECK_INT(decimal_places("JPY"), 0);
    CHECK_INT(decimal_places("XYZ"), 2);
    CHECK_TEXT(currencies(&count)[0], "CHF");
    CHECK_INT(count, 6);
}
