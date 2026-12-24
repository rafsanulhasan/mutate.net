#ifndef CALCULATOR_PARSER_H
#define CALCULATOR_PARSER_H

#include "calculator/error.h"
#include "calculator/tokenizer.h"
#include "calculator/variables.h"

// Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign, then ^ (right to
// left), then !. The tokens end with an end token.
CalcStatus calc_parse(const Token *tokens, const Variables *variables, double *result, CalcError *error);

#endif
