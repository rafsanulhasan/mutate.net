#include <stdio.h>

#include "calculator/number_bases.h"
#include "calculator/session.h"
#include "check.h"
#include "support.h"

// Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
// parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.

typedef struct {
    const char *text;
    double want;
} Line;

static void check_worksheet(const Line *lines, size_t count)
{
    Session session;
    session_init(&session);
    for (size_t i = 0; i < count; i++) {
        CHECK_NUMBER(evaluate(&session, lines[i].text), lines[i].want);
    }

    session_free(&session);
}

TEST(a_right_triangle)
{
    static const Line lines[] = {
        {"a = 3", 3},
        {"b = 4", 4},
        {"c = sqrt(a ^ 2 + b ^ 2)", 5},
        {"round(sin(1) ^ 2 + cos(1) ^ 2, 12)", 1},
        {"cos(1)", 0.5403023058681398},
        {"c * +-2", -10},
    };
    check_worksheet(lines, COUNT_OF(lines));
}

TEST(a_loan_of_1000_over_3_years)
{
    Session session;
    session_init(&session);
    evaluate(&session, "rate = 0.069 / 12");
    evaluate(&session, "growth = (1 + rate) ^ 36");
    evaluate(&session, "payment = round(1000 * rate * growth / (growth - 1), 2)");
    CHECK_NUMBER(session_answer(&session), 30.83);
    session_memory_add(&session);
    CHECK_NUMBER(evaluate(&session, "round(payment * 36 - 1000, 2)"), 109.88);
    CHECK_NUMBER(session_memory_recall(&session), 30.83);
    CHECK_INT(session.history_count, 4);
    session_free(&session);
}

TEST(circles_and_growth_use_the_constants)
{
    static const Line lines[] = {{"A = 2", 2}, {"round(pi * A ^ 2, 2)", 12.57}, {"round(e ^ A, 2)", 7.39}};
    check_worksheet(lines, COUNT_OF(lines));
}

TEST(numbers_in_other_bases)
{
    Session session;
    char text[BASE_TEXT_SIZE];
    int64_t value;
    CalcError error;
    session_init(&session);
    int64_t answer = (int64_t)evaluate(&session, "2 ^ 8 - 1");
    REQUIRE(calc_format_base(answer, 2, text, &error) == CALC_OK);
    CHECK_TEXT(text, "11111111");
    REQUIRE(calc_format_base(answer, 16, text, &error) == CALC_OK);
    CHECK_TEXT(text, "FF");
    REQUIRE(calc_parse_base("ff", 16, &value, &error) == CALC_OK);
    CHECK_NUMBER((double)value, session_answer(&session));
    session_free(&session);
}

TEST(whole_numbers)
{
    static const Line lines[] = {
        {"lcm(0, 0)", 0}, {"lcm(0, 5)", 0}, {"lcm(5, 0)", 0}, {"gcd(0, 7)", 7}, {"lcm(-4, 6)", 12}, {"5!", 120},
    };
    check_worksheet(lines, COUNT_OF(lines));
}

static void check_mistake(const char *line, const char *message)
{
    Session session;
    double result;
    CalcError error;
    session_init(&session);
    evaluate(&session, "x = 5");
    CHECK_FAILS(session_evaluate(&session, line, &result, &error), error, message);

    char assignment[40];
    snprintf(assignment, sizeof assignment, "x = %s", line);
    CHECK(session_evaluate(&session, assignment, &result, &error) == CALC_FAILED);

    CHECK_NUMBER(session_answer(&session), 5);
    CHECK_NUMBER(evaluate(&session, "x"), 5);
    REQUIRE(session.history_count == 2);
    CHECK_TEXT(session.history[0].expression, "x = 5");
    CHECK_NUMBER(session.history[0].result, 5);
    CHECK_TEXT(session.history[1].expression, "x");
    CHECK_NUMBER(session.history[1].result, 5);
    session_free(&session);
}

TEST(a_mistake_is_explained_and_leaves_the_worksheet_as_it_was)
{
    check_mistake("sqrt(-1)", "the root of a negative number is not real");
    check_mistake("ln(0)", "the logarithm is not defined");
    check_mistake("log(2, 1)", "the logarithm is not defined");
    check_mistake("(-1)!", "the factorial needs a whole number from 0 to 170");
    check_mistake("171!", "the factorial needs a whole number from 0 to 170");
    check_mistake("2.5!", "the factorial needs a whole number from 0 to 170");
    check_mistake("(-8) ^ 0.5", "the power is not a real number");
    check_mistake("round(1, 16)", "round to 0 to 15 digits");
    check_mistake("round(1, -1)", "round to 0 to 15 digits");
    check_mistake("round(1, 2, 3)", "wrong number of arguments for 'round'");
    check_mistake("round()", "wrong number of arguments for 'round'");
    check_mistake("log()", "wrong number of arguments for 'log'");
    check_mistake("lcm(1)", "wrong number of arguments for 'lcm'");
    check_mistake("lcm(1, 2, 3)", "wrong number of arguments for 'lcm'");
    check_mistake("gcd(1, 2, 3)", "wrong number of arguments for 'gcd'");
    check_mistake("mean()", "at least one value is needed");
    check_mistake("min()", "at least one value is needed");
    check_mistake("max()", "at least one value is needed");
    check_mistake("median()", "at least one value is needed");
    check_mistake("stdev()", "at least one value is needed");
    check_mistake("1.2.3", "'1.2.3' is not a number");
    check_mistake("2 $ 3", "unexpected '$' at 2");
}
