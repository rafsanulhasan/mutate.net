#include "calculator/tokenizer.h"

#include <string.h>

#include "check.h"
#include "support.h"

static TokenList tokenize(const char *text)
{
    TokenList tokens;
    CalcError error;
    REQUIRE(calc_tokenize(text, &tokens, &error) == CALC_OK);
    return tokens;
}

static void check_texts(const char *text, const char *const *want, size_t count)
{
    TokenList tokens = tokenize(text);
    REQUIRE(tokens.count == count);
    for (size_t i = 0; i < count; i++) {
        CHECK_TEXT(tokens.items[i].text, want[i]);
    }

    token_list_free(&tokens);
}

TEST(reads_a_number)
{
    static const struct {
        const char *text;
        double value;
    } cases[] = {{"7", 7}, {"12.5", 12.5}, {".5", 0.5}, {"2e3", 2000}, {"25e-1", 2.5}, {"1e+2", 100}, {"90", 90}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        TokenList tokens = tokenize(cases[i].text);
        REQUIRE(tokens.count == 2);
        CHECK_INT(tokens.items[0].kind, TOKEN_NUMBER);
        CHECK_TEXT(tokens.items[0].text, cases[i].text);
        CHECK_NUMBER(tokens.items[0].value, cases[i].value);
        CHECK_INT(tokens.items[0].position, 0);
        CHECK_INT(tokens.items[1].kind, TOKEN_END);
        CHECK_TEXT(tokens.items[1].text, "");
        CHECK_NUMBER(tokens.items[1].value, 0);
        CHECK_INT(tokens.items[1].position, strlen(cases[i].text));
        token_list_free(&tokens);
    }
}

TEST(splits_names_numbers_and_symbols)
{
    static const char text[] = "x_1 +\t2*Zz(a9)";
    static const char *const texts[] = {"x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""};
    static const size_t positions[] = {0, 4, 6, 7, 8, 10, 11, 13, 14};
    check_texts(text, texts, COUNT_OF(texts));

    TokenList tokens = tokenize(text);
    for (size_t i = 0; i < COUNT_OF(positions); i++) {
        CHECK_INT(tokens.items[i].position, positions[i]);
    }

    CHECK_INT(tokens.items[0].kind, TOKEN_NAME);
    CHECK_INT(tokens.items[1].kind, TOKEN_SYMBOL);
    token_list_free(&tokens);
}

TEST(an_e_without_digits_is_a_name)
{
    check_texts("2e", (const char *const[]){"2", "e", ""}, 3);
    check_texts("2e+", (const char *const[]){"2", "e", "+", ""}, 4);
}

TEST(rejects_what_it_does_not_know)
{
    static const struct {
        const char *text;
        const char *message;
    } cases[] = {
        {"1.2.3", "'1.2.3' is not a number"},
        {".", "'.' is not a number"},
        {"1 # 2", "unexpected '#' at 2"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        TokenList tokens;
        CalcError error;
        CHECK_FAILS(calc_tokenize(cases[i].text, &tokens, &error), error, cases[i].message);
    }
}
