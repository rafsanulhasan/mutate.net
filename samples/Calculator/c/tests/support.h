#ifndef SUPPORT_H
#define SUPPORT_H

#include <stdbool.h>

#include "calculator/error.h"
#include "calculator/session.h"

// Compares to 12 decimals.
bool close_to(double got, double want);

// Checks that a call worked with a result, or failed with a message.
#define CHECK_VALUE(call, result, want) (REQUIRE((call) == CALC_OK), CHECK_NUMBER(result, want))
#define CHECK_FAILS(call, error, want) (REQUIRE((call) == CALC_FAILED), CHECK_TEXT((error).message, want))

// Evaluates an expression that must work.
double evaluate(Session *session, const char *expression);

#endif
