#include "domain/amount.h"

#include "check.h"

TEST(div_round_rounds_half_to_even)
{
    static const struct {
        int64_t dividend;
        int64_t divisor;
        int64_t want;
    } cases[] = {
        {0, 7, 0}, {12, 4, 3}, {7, 3, 2}, {8, 3, 3}, {5, 2, 2}, {7, 2, 4}, {-5, 2, -2}, {-7, 2, -4}, {-7, 3, -2}, {-8, 3, -3},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(div_round(cases[i].dividend, cases[i].divisor), cases[i].want);
    }
}

TEST(amounts_as_text)
{
    static const struct {
        Amount amount;
        const char *text;
        const char *grouped;
    } cases[] = {
        {0, "0.00", "0.00"},
        {5, "0.05", "0.05"},
        {-5, "-0.05", "-0.05"},
        {99999, "999.99", "999.99"},
        {WHOLE(1000), "1000.00", "1,000.00"},
        {WHOLE(-100000), "-100000.00", "-100,000.00"},
        {123456789, "1234567.89", "1,234,567.89"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_TEXT(amount_text(cases[i].amount).text, cases[i].text);
        CHECK_TEXT(amount_grouped(cases[i].amount).text, cases[i].grouped);
    }
}

TEST(rates_as_percent_round_half_away_from_zero)
{
    static const struct {
        Rate rate;
        const char *want;
    } cases[] = {{42500, "4.25 %"}, {16250, "1.63 %"}, {20250, "2.03 %"}, {-16250, "-1.63 %"}, {RATE_SCALE, "100.00 %"}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_TEXT(rate_percent(cases[i].rate).text, cases[i].want);
    }
}
