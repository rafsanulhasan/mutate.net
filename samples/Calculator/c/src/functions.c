#include "calculator/functions.h"

#include <math.h>
#include <stdbool.h>
#include <stdint.h>
#include <string.h>

#include "calculator/arithmetic.h"
#include "calculator/statistics.h"
#include "constants.h"

typedef struct {
    size_t least;
    size_t most;
} ArgumentCount;

static bool is(const char *name, const char *other)
{
    return strcmp(name, other) == 0;
}

// The least and most arguments a function takes.
static ArgumentCount argument_count(const char *name)
{
    if (is(name, "sqrt") || is(name, "abs") || is(name, "sin") || is(name, "cos") || is(name, "tan") || is(name, "ln")) {
        return (ArgumentCount){1, 1};
    }

    if (is(name, "log") || is(name, "round")) {
        return (ArgumentCount){1, 2};
    }

    if (is(name, "gcd") || is(name, "lcm")) {
        return (ArgumentCount){2, 2};
    }

    return (ArgumentCount){0, SIZE_MAX};
}

static CalcStatus give(double value, double *result)
{
    *result = value;
    return CALC_OK;
}

CalcStatus calc_call(const char *name, const double *arguments, size_t count, double *result, CalcError *error)
{
    ArgumentCount allowed = argument_count(name);
    if (count < allowed.least || count > allowed.most) {
        return calc_fail(error, "wrong number of arguments for '%s'", name);
    }

    if (is(name, "sqrt")) {
        return calc_square_root(arguments[0], result, error);
    }

    if (is(name, "abs")) {
        return give(fabs(arguments[0]), result);
    }

    if (is(name, "sin")) {
        return give(sin(arguments[0]), result);
    }

    if (is(name, "cos")) {
        return give(cos(arguments[0]), result);
    }

    if (is(name, "tan")) {
        return give(tan(arguments[0]), result);
    }

    if (is(name, "ln")) {
        return calc_logarithm(arguments[0], CALC_E, result, error);
    }

    if (is(name, "log")) {
        double base = count == 2 ? arguments[1] : 10;
        return calc_logarithm(arguments[0], base, result, error);
    }

    if (is(name, "round")) {
        int digits = count == 2 ? (int)arguments[1] : 0;
        return calc_round(arguments[0], digits, result, error);
    }

    if (is(name, "gcd")) {
        return give((double)calc_greatest_common_divisor((int64_t)arguments[0], (int64_t)arguments[1]), result);
    }

    if (is(name, "lcm")) {
        return give((double)calc_least_common_multiple((int64_t)arguments[0], (int64_t)arguments[1]), result);
    }

    if (is(name, "sum")) {
        return give(calc_sum(arguments, count), result);
    }

    if (is(name, "mean")) {
        return calc_mean(arguments, count, result, error);
    }

    if (is(name, "median")) {
        return calc_median(arguments, count, result, error);
    }

    if (is(name, "stdev")) {
        return calc_standard_deviation(arguments, count, result, error);
    }

    if (is(name, "min")) {
        return calc_smallest(arguments, count, result, error);
    }

    if (is(name, "max")) {
        return calc_largest(arguments, count, result, error);
    }

    return calc_fail(error, "unknown function '%s'", name);
}
