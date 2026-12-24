#include "calculator/tokenizer.h"

#include <math.h>
#include <stdbool.h>
#include <stdlib.h>
#include <string.h>

#include "memory.h"

static const char symbols[] = "+-*/%^!(),=";

static bool is_digit(char c)
{
    return c >= '0' && c <= '9';
}

static bool is_letter(char c)
{
    return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
}

// The end of digits, an optional fraction and an optional exponent ("12.5e-3").
static size_t number_end(const char *text, size_t start)
{
    size_t end = start;
    while (is_digit(text[end]) || text[end] == '.') {
        end++;
    }

    if (text[end] == 'e') {
        size_t exponent = end + 1;
        if (text[exponent] == '+' || text[exponent] == '-') {
            exponent++;
        }

        if (is_digit(text[exponent])) {
            end = exponent;
            while (is_digit(text[end])) {
                end++;
            }
        }
    }

    return end;
}

// The bytes of one character in UTF-8.
static int character_length(const char *text)
{
    int length = 1;
    while ((text[length] & 0xC0) == 0x80) {
        length++;
    }

    return length;
}

static Token *add_token(TokenList *tokens, TokenKind kind, const char *text, size_t start, size_t end)
{
    tokens->items = grow(tokens->items, tokens->count, &tokens->capacity, sizeof *tokens->items);
    Token *token = &tokens->items[tokens->count++];
    *token = (Token){kind, copy_text(text + start, end - start), 0, start};
    return token;
}

static CalcStatus read_tokens(const char *text, TokenList *tokens, CalcError *error)
{
    size_t position = 0;
    while (text[position] != '\0') {
        char c = text[position];
        if (c == ' ' || c == '\t') {
            position++;
        } else if (is_digit(c) || c == '.') {
            size_t end = number_end(text, position);
            Token *number = add_token(tokens, TOKEN_NUMBER, text, position, end);
            char *rest;
            number->value = strtod(number->text, &rest);
            if (*rest != '\0' || isinf(number->value)) {
                return calc_fail(error, "'%s' is not a number", number->text);
            }

            position = end;
        } else if (is_letter(c)) {
            size_t end = position + 1;
            while (is_letter(text[end]) || is_digit(text[end])) {
                end++;
            }

            add_token(tokens, TOKEN_NAME, text, position, end);
            position = end;
        } else if (strchr(symbols, c) != NULL) {
            add_token(tokens, TOKEN_SYMBOL, text, position, position + 1);
            position++;
        } else {
            return calc_fail(error, "unexpected '%.*s' at %zu", character_length(text + position), text + position, position);
        }
    }

    add_token(tokens, TOKEN_END, text, position, position);
    return CALC_OK;
}

CalcStatus calc_tokenize(const char *text, TokenList *tokens, CalcError *error)
{
    *tokens = (TokenList){0};
    CalcStatus status = read_tokens(text, tokens, error);
    if (status != CALC_OK) {
        token_list_free(tokens);
    }

    return status;
}

void token_list_free(TokenList *tokens)
{
    for (size_t i = 0; i < tokens->count; i++) {
        free(tokens->items[i].text);
    }

    free(tokens->items);
    *tokens = (TokenList){0};
}
