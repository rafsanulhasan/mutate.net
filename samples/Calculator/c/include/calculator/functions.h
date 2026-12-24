#ifndef CALCULATOR_FUNCTIONS_H
#define CALCULATOR_FUNCTIONS_H

#include <stddef.h>

#include "calculator/error.h"

// Calls the function an expression names.
CalcStatus calc_call(const char *name, const double *arguments, size_t count, double *result, CalcError *error);

#endif
