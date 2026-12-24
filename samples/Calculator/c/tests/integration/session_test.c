#include "calculator/session.h"

#include <stdio.h>

#include "check.h"
#include "support.h"

TEST(keeps_the_last_answer)
{
    Session session;
    session_init(&session);
    CHECK_NUMBER(session_answer(&session), 0);
    evaluate(&session, "6 * 7");
    CHECK_NUMBER(session_answer(&session), 42);
    CHECK_NUMBER(evaluate(&session, "ans + 1"), 43);
    session_free(&session);
}

TEST(keeps_variables)
{
    Session session;
    session_init(&session);
    CHECK_NUMBER(evaluate(&session, "x = 2 * 3"), 6);
    CHECK_NUMBER(evaluate(&session, "x ^ 2"), 36);
    CHECK_NUMBER(evaluate(&session, "x = x + 1"), 7);
    CHECK_NUMBER(evaluate(&session, "x"), 7);
    session_free(&session);
}

TEST(constants_cannot_be_changed)
{
    static const char *const lines[][2] = {
        {"pi = 1", "'pi' cannot be changed"},
        {"e = 1", "'e' cannot be changed"},
        {"ans = 1", "'ans' cannot be changed"},
    };
    for (size_t i = 0; i < COUNT_OF(lines); i++) {
        Session session;
        double result;
        CalcError error;
        session_init(&session);
        CHECK_FAILS(session_evaluate(&session, lines[i][0], &result, &error), error, lines[i][1]);
        session_free(&session);
    }
}

TEST(an_assignment_needs_a_name_and_a_value)
{
    Session session;
    double result;
    CalcError error;
    session_init(&session);
    CHECK(session_evaluate(&session, "1 = 2", &result, &error) == CALC_FAILED);
    CHECK(session_evaluate(&session, "x =", &result, &error) == CALC_FAILED);
    session_free(&session);
}

TEST(the_memory_adds_subtracts_recalls_and_clears)
{
    Session session;
    session_init(&session);
    evaluate(&session, "5");
    session_memory_add(&session);
    session_memory_add(&session);
    evaluate(&session, "3");
    session_memory_subtract(&session);
    CHECK_NUMBER(session.memory, 7);
    CHECK_NUMBER(session_memory_recall(&session), 7);
    CHECK_NUMBER(session_answer(&session), 7);
    session_memory_clear(&session);
    CHECK_NUMBER(session.memory, 0);
    session_free(&session);
}

TEST(keeps_a_history)
{
    Session session;
    session_init(&session);
    evaluate(&session, " 1 + 1 ");
    evaluate(&session, "y = 5");
    REQUIRE(session.history_count == 2);
    CHECK_TEXT(session.history[0].expression, "1 + 1");
    CHECK_NUMBER(session.history[0].result, 2);
    CHECK_TEXT(session.history[1].expression, "y = 5");
    CHECK_NUMBER(session.history[1].result, 5);

    session_clear_history(&session);
    CHECK_INT(session.history_count, 0);
    session_free(&session);
}

TEST(the_history_drops_its_oldest_line)
{
    Session session;
    session_init(&session);
    for (int i = 1; i <= HISTORY_LIMIT; i++) {
        char line[12];
        snprintf(line, sizeof line, "%d", i);
        evaluate(&session, line);
    }

    REQUIRE(session.history_count == 20);
    CHECK_NUMBER(session.history[0].result, 1);

    evaluate(&session, "21");
    REQUIRE(session.history_count == 20);
    CHECK_NUMBER(session.history[0].result, 2);
    CHECK_NUMBER(session.history[19].result, 21);
    session_free(&session);
}
