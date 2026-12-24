#include "calculator/session.h"

#include <ctype.h>
#include <stdbool.h>
#include <stdlib.h>
#include <string.h>

#include "calculator/parser.h"
#include "calculator/tokenizer.h"
#include "constants.h"
#include "memory.h"

static bool is_reserved(const char *name)
{
    return strcmp(name, "pi") == 0 || strcmp(name, "e") == 0 || strcmp(name, "ans") == 0;
}

static char *copy_trimmed(const char *text)
{
    while (isspace((unsigned char)*text)) {
        text++;
    }

    size_t length = strlen(text);
    while (length > 0 && isspace((unsigned char)text[length - 1])) {
        length--;
    }

    return copy_text(text, length);
}

static void remember(Session *session, const char *expression, double result)
{
    if (session->history_count == HISTORY_LIMIT) {
        free(session->history[0].expression);
        session->history_count--;
        memmove(session->history, session->history + 1, session->history_count * sizeof session->history[0]);
    }

    session->history[session->history_count++] = (HistoryEntry){copy_trimmed(expression), result};
}

void session_init(Session *session)
{
    *session = (Session){0};
    variables_set(&session->variables, "pi", CALC_PI);
    variables_set(&session->variables, "e", CALC_E);
    variables_set(&session->variables, "ans", 0);
}

void session_free(Session *session)
{
    session_clear_history(session);
    variables_free(&session->variables);
}

double session_answer(const Session *session)
{
    return *variables_find(&session->variables, "ans");
}

static CalcStatus evaluate_tokens(Session *session, const TokenList *tokens, double *result, CalcError *error)
{
    const Token *first = tokens->items;
    const char *name = first->text;
    bool assigns = tokens->count > 2 && first->kind == TOKEN_NAME && strcmp(first[1].text, "=") == 0;
    if (assigns) {
        if (is_reserved(name)) {
            return calc_fail(error, "'%s' cannot be changed", name);
        }

        first += 2;
    }

    if (calc_parse(first, &session->variables, result, error) != CALC_OK) {
        return CALC_FAILED;
    }

    if (assigns) {
        variables_set(&session->variables, name, *result);
    }

    return CALC_OK;
}

CalcStatus session_evaluate(Session *session, const char *expression, double *result, CalcError *error)
{
    TokenList tokens;
    if (calc_tokenize(expression, &tokens, error) != CALC_OK) {
        return CALC_FAILED;
    }

    CalcStatus status = evaluate_tokens(session, &tokens, result, error);
    if (status == CALC_OK) {
        variables_set(&session->variables, "ans", *result);
        remember(session, expression, *result);
    }

    token_list_free(&tokens);
    return status;
}

void session_memory_add(Session *session)
{
    session->memory += session_answer(session);
}

void session_memory_subtract(Session *session)
{
    session->memory -= session_answer(session);
}

void session_memory_clear(Session *session)
{
    session->memory = 0;
}

double session_memory_recall(Session *session)
{
    variables_set(&session->variables, "ans", session->memory);
    return session->memory;
}

void session_clear_history(Session *session)
{
    for (size_t i = 0; i < session->history_count; i++) {
        free(session->history[i].expression);
    }

    session->history_count = 0;
}
