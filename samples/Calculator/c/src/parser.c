#include "calculator/parser.h"

#include <stdbool.h>
#include <stdlib.h>
#include <string.h>

#include "calculator/arithmetic.h"
#include "calculator/functions.h"
#include "memory.h"

typedef struct {
    const Token *next;
    const Variables *variables;
    CalcError *error;
} Parser;

typedef struct {
    double *items;
    size_t count;
    size_t capacity;
} Arguments;

static CalcStatus parse_sum(Parser *parser, double *result);
static CalcStatus parse_signed(Parser *parser, double *result);

static bool accept(Parser *parser, const char *symbol)
{
    if (parser->next->kind == TOKEN_SYMBOL && strcmp(parser->next->text, symbol) == 0) {
        parser->next++;
        return true;
    }

    return false;
}

static CalcStatus expect(Parser *parser, const char *symbol)
{
    if (!accept(parser, symbol)) {
        return calc_fail(parser->error, "expected '%s' at %zu", symbol, parser->next->position);
    }

    return CALC_OK;
}

static CalcStatus parse_variable(Parser *parser, const char *name, double *result)
{
    const double *value = variables_find(parser->variables, name);
    if (value == NULL) {
        return calc_fail(parser->error, "unknown name '%s'", name);
    }

    *result = *value;
    return CALC_OK;
}

static CalcStatus parse_arguments(Parser *parser, Arguments *arguments)
{
    if (accept(parser, ")")) {
        return CALC_OK;
    }

    do {
        double value;
        if (parse_sum(parser, &value) != CALC_OK) {
            return CALC_FAILED;
        }

        arguments->items = grow(arguments->items, arguments->count, &arguments->capacity, sizeof *arguments->items);
        arguments->items[arguments->count++] = value;
    } while (accept(parser, ","));

    return expect(parser, ")");
}

static CalcStatus parse_call(Parser *parser, const char *name, double *result)
{
    Arguments arguments = {0};
    CalcStatus status = parse_arguments(parser, &arguments);
    if (status == CALC_OK) {
        status = calc_call(name, arguments.items, arguments.count, result, parser->error);
    }

    free(arguments.items);
    return status;
}

static CalcStatus parse_primary(Parser *parser, double *result)
{
    const Token *token = parser->next;
    if (token->kind == TOKEN_NUMBER) {
        parser->next++;
        *result = token->value;
        return CALC_OK;
    }

    if (token->kind == TOKEN_NAME) {
        parser->next++;
        if (!accept(parser, "(")) {
            return parse_variable(parser, token->text, result);
        }

        return parse_call(parser, token->text, result);
    }

    if (accept(parser, "(")) {
        if (parse_sum(parser, result) != CALC_OK) {
            return CALC_FAILED;
        }

        return expect(parser, ")");
    }

    if (token->kind == TOKEN_END) {
        return calc_fail(parser->error, "the expression is not complete");
    }

    return calc_fail(parser->error, "unexpected '%s' at %zu", token->text, token->position);
}

static CalcStatus parse_postfix(Parser *parser, double *result)
{
    CalcStatus status = parse_primary(parser, result);
    while (status == CALC_OK && accept(parser, "!")) {
        status = calc_factorial(*result, result, parser->error);
    }

    return status;
}

static CalcStatus parse_power(Parser *parser, double *result)
{
    CalcStatus status = parse_postfix(parser, result);
    if (status != CALC_OK || !accept(parser, "^")) {
        return status;
    }

    double exponent;
    if (parse_signed(parser, &exponent) != CALC_OK) {
        return CALC_FAILED;
    }

    return calc_power(*result, exponent, result, parser->error);
}

static CalcStatus parse_signed(Parser *parser, double *result)
{
    if (accept(parser, "-")) {
        CalcStatus status = parse_signed(parser, result);
        if (status == CALC_OK) {
            *result = -*result;
        }

        return status;
    }

    if (accept(parser, "+")) {
        return parse_signed(parser, result);
    }

    return parse_power(parser, result);
}

static CalcStatus parse_product(Parser *parser, double *result)
{
    CalcStatus status = parse_signed(parser, result);
    while (status == CALC_OK) {
        double right;
        if (accept(parser, "*")) {
            status = parse_signed(parser, &right);
            if (status == CALC_OK) {
                *result *= right;
            }
        } else if (accept(parser, "/")) {
            status = parse_signed(parser, &right);
            if (status == CALC_OK) {
                status = calc_divide(*result, right, result, parser->error);
            }
        } else if (accept(parser, "%")) {
            status = parse_signed(parser, &right);
            if (status == CALC_OK) {
                status = calc_modulo(*result, right, result, parser->error);
            }
        } else {
            return CALC_OK;
        }
    }

    return status;
}

static CalcStatus parse_sum(Parser *parser, double *result)
{
    CalcStatus status = parse_product(parser, result);
    while (status == CALC_OK) {
        double right;
        if (accept(parser, "+")) {
            status = parse_product(parser, &right);
            if (status == CALC_OK) {
                *result += right;
            }
        } else if (accept(parser, "-")) {
            status = parse_product(parser, &right);
            if (status == CALC_OK) {
                *result -= right;
            }
        } else {
            return CALC_OK;
        }
    }

    return status;
}

CalcStatus calc_parse(const Token *tokens, const Variables *variables, double *result, CalcError *error)
{
    Parser parser = {tokens, variables, error};
    double value;
    if (parse_sum(&parser, &value) != CALC_OK) {
        return CALC_FAILED;
    }

    if (parser.next->kind != TOKEN_END) {
        return calc_fail(error, "unexpected '%s' at %zu", parser.next->text, parser.next->position);
    }

    *result = value;
    return CALC_OK;
}
