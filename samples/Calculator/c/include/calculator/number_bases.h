#ifndef CALCULATOR_NUMBER_BASES_H
#define CALCULATOR_NUMBER_BASES_H

#include <stdint.h>

#include "calculator/error.h"

// Room for a sign, 64 binary digits and the end of the text.
#define BASE_TEXT_SIZE 66

// Writes a whole number in base 2 to 36.
CalcStatus calc_format_base(int64_t value, int base, char text[BASE_TEXT_SIZE], CalcError *error);

// Reads a whole number in base 2 to 36.
CalcStatus calc_parse_base(const char *text, int base, int64_t *result, CalcError *error);

#endif
