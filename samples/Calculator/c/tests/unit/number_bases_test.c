#include "calculator/number_bases.h"

#include "check.h"
#include "support.h"

TEST(formats_and_parses)
{
    static const struct {
        int64_t value;
        int base;
        const char *text;
    } cases[] = {{10, 2, "1010"}, {255, 16, "FF"}, {-255, 16, "-FF"}, {35, 36, "Z"}, {0, 2, "0"}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        char text[BASE_TEXT_SIZE];
        int64_t value;
        CalcError error;
        REQUIRE(calc_format_base(cases[i].value, cases[i].base, text, &error) == CALC_OK);
        CHECK_TEXT(text, cases[i].text);
        REQUIRE(calc_parse_base(cases[i].text, cases[i].base, &value, &error) == CALC_OK);
        CHECK_INT(value, cases[i].value);
    }
}

TEST(parses_lower_case)
{
    int64_t value;
    CalcError error;
    REQUIRE(calc_parse_base("ff", 16, &value, &error) == CALC_OK);
    CHECK_INT(value, 255);
}

TEST(rejects_other_text)
{
    static const struct {
        const char *text;
        int base;
        const char *message;
    } cases[] = {
        {"", 10, "a number needs digits"},
        {"-", 10, "a number needs digits"},
        {"12", 2, "'2' is not a digit in base 2"},
        {"1?", 10, "'?' is not a digit in base 10"},
        {"1", 1, "the base must be 2 to 36"},
        {"1", 37, "the base must be 2 to 36"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        int64_t value;
        CalcError error;
        CHECK_FAILS(calc_parse_base(cases[i].text, cases[i].base, &value, &error), error, cases[i].message);
    }
}

TEST(formats_in_base_2_to_36_only)
{
    char text[BASE_TEXT_SIZE];
    CalcError error;
    CHECK(calc_format_base(1, 1, text, &error) == CALC_FAILED);
    CHECK(calc_format_base(1, 37, text, &error) == CALC_FAILED);
}
