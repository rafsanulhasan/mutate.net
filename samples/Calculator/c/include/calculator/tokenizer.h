#ifndef CALCULATOR_TOKENIZER_H
#define CALCULATOR_TOKENIZER_H

#include <stddef.h>

#include "calculator/error.h"

typedef enum {
    TOKEN_NUMBER,
    TOKEN_NAME,
    TOKEN_SYMBOL,
    TOKEN_END,
} TokenKind;

// One piece of an expression, and where it starts. The list that holds it owns the text.
typedef struct {
    TokenKind kind;
    char *text;
    double value;
    size_t position;
} Token;

typedef struct {
    Token *items;
    size_t count;
    size_t capacity;
} TokenList;

// Splits an expression into numbers, names and symbols, with an end token after them. The caller frees the list with
// token_list_free; there is nothing to free after a failure.
CalcStatus calc_tokenize(const char *text, TokenList *tokens, CalcError *error);

void token_list_free(TokenList *tokens);

#endif
