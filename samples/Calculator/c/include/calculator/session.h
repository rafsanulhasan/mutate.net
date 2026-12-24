#ifndef CALCULATOR_SESSION_H
#define CALCULATOR_SESSION_H

#include <stddef.h>

#include "calculator/error.h"
#include "calculator/variables.h"

// The number of lines a session remembers.
#define HISTORY_LIMIT 20

// One line of the history. The session owns the text.
typedef struct {
    char *expression;
    double result;
} HistoryEntry;

// A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history with the oldest
// line first. Start with session_init and end with session_free.
typedef struct {
    Variables variables;
    HistoryEntry history[HISTORY_LIMIT];
    size_t history_count;
    double memory;
} Session;

// Makes a session that knows pi and e.
void session_init(Session *session);

void session_free(Session *session);

// The last answer.
double session_answer(const Session *session);

// Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x. A failure changes nothing.
CalcStatus session_evaluate(Session *session, const char *expression, double *result, CalcError *error);

// Adds the last answer to the memory.
void session_memory_add(Session *session);

// Takes the last answer off the memory.
void session_memory_subtract(Session *session);

void session_memory_clear(Session *session);

// Makes the memory the last answer.
double session_memory_recall(Session *session);

void session_clear_history(Session *session);

#endif
