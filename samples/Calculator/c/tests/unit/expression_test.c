#include <stdio.h>

#include "calculator/parser.h"
#include "calculator/tokenizer.h"
#include "calculator/variables.h"
#include "check.h"
#include "support.h"

typedef struct {
    const char *expression;
    double want;
} Example;

// Sends an expression through the tokenizer and the parser, without a session around them.
static CalcStatus work_out(const char *expression, double *result, CalcError *error)
{
    TokenList tokens;
    if (calc_tokenize(expression, &tokens, error) != CALC_OK) {
        return CALC_FAILED;
    }

    Variables variables = {0};
    variables_set(&variables, "pi", 3.14159265358979323846);
    variables_set(&variables, "e", 2.71828182845904523536);
    CalcStatus status = calc_parse(tokens.items, &variables, result, error);
    variables_free(&variables);
    token_list_free(&tokens);
    return status;
}

static void check_examples(const Example *examples, size_t count)
{
    for (size_t i = 0; i < count; i++) {
        double result;
        CalcError error;
        if (work_out(examples[i].expression, &result, &error) != CALC_OK || !close_to(result, examples[i].want)) {
            fprintf(stderr, "%s\n", examples[i].expression);
            CHECK(false);
        }
    }
}

TEST(evaluates)
{
    static const Example examples[] = {
        {"1 + 2", 3},
        {"7 - 2 - 1", 4},
        {"2 + 3 * 4", 14},
        {"(2 + 3) * 4", 20},
        {"12 / 4 / 3", 1},
        {"7 % 4", 3},
        {"-7 % 4", 1},
        {"-3 + 5", 2},
        {"+3", 3},
        {"--3", 3},
        {"2 ^ 3 ^ 2", 512},
        {"-2 ^ 2", -4},
        {"2 ^ -1", 0.5},
        {"3! + 1", 7},
        {"3!!", 720},
        {"2 * pi", 6.283185307179586},
    };
    check_examples(examples, COUNT_OF(examples));
}

TEST(calls_functions)
{
    static const Example examples[] = {
        {"sqrt(16)", 4},
        {"abs(-3)", 3},
        {"sin(0)", 0},
        {"cos(0)", 1},
        {"tan(0)", 0},
        {"sin(1)", 0.8414709848078965},
        {"tan(1)", 1.5574077246549023},
        {"ln(e)", 1},
        {"log(1000)", 3},
        {"log(8, 2)", 3},
        {"round(2.5)", 3},
        {"round(2.345, 1)", 2.3},
        {"gcd(12, 18)", 6},
        {"lcm(4, 6)", 12},
        {"sum()", 0},
        {"sum(1, 2, 3)", 6},
        {"mean(1, 2, 6)", 3},
        {"median(5, 1, 3)", 3},
        {"stdev(2, 4, 4, 4, 5, 5, 7, 9)", 2},
        {"min(3, 1, 2)", 1},
        {"max(1, 3, 2)", 3},
    };
    check_examples(examples, COUNT_OF(examples));
}

TEST(explains_what_is_wrong)
{
    static const struct {
        const char *expression;
        const char *message;
    } cases[] = {
        {"", "the expression is not complete"},
        {"1 +", "the expression is not complete"},
        {"1 2", "unexpected '2' at 2"},
        {"* 2", "unexpected '*' at 0"},
        {"(1 + 2", "expected ')' at 6"},
        {"sum(1, 2", "expected ')' at 8"},
        {"nope", "unknown name 'nope'"},
        {"nope(1)", "unknown function 'nope'"},
        {"sqrt(1, 2)", "wrong number of arguments for 'sqrt'"},
        {"sqrt()", "wrong number of arguments for 'sqrt'"},
        {"log(1, 2, 3)", "wrong number of arguments for 'log'"},
        {"gcd(1)", "wrong number of arguments for 'gcd'"},
        {"1 / 0", "cannot divide by zero"},
        {"1 % 0", "cannot divide by zero"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        double result;
        CalcError error;
        CHECK_FAILS(work_out(cases[i].expression, &result, &error), error, cases[i].message);
    }
}
