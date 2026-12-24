#include "calculator/arithmetic.h"

#include <math.h>

CalcStatus calc_divide(double left, double right, double *result, CalcError *error)
{
    if (right == 0) {
        return calc_fail(error, "cannot divide by zero");
    }

    *result = left / right;
    return CALC_OK;
}

CalcStatus calc_modulo(double left, double right, double *result, CalcError *error)
{
    if (right == 0) {
        return calc_fail(error, "cannot divide by zero");
    }

    *result = left - right * floor(left / right);
    return CALC_OK;
}

CalcStatus calc_power(double value, double exponent, double *result, CalcError *error)
{
    if (value == 0 && exponent < 0) {
        return calc_fail(error, "cannot divide by zero");
    }

    double power = pow(value, exponent);
    if (isnan(power)) {
        return calc_fail(error, "the power is not a real number");
    }

    *result = power;
    return CALC_OK;
}

CalcStatus calc_square_root(double value, double *result, CalcError *error)
{
    if (value < 0) {
        return calc_fail(error, "the root of a negative number is not real");
    }

    *result = sqrt(value);
    return CALC_OK;
}

CalcStatus calc_logarithm(double value, double base, double *result, CalcError *error)
{
    if (value <= 0 || base <= 0 || base == 1) {
        return calc_fail(error, "the logarithm is not defined");
    }

    *result = log(value) / log(base);
    return CALC_OK;
}

CalcStatus calc_factorial(double value, double *result, CalcError *error)
{
    if (value < 0 || value != floor(value) || value > LARGEST_FACTORIAL) {
        return calc_fail(error, "the factorial needs a whole number from 0 to %d", LARGEST_FACTORIAL);
    }

    double product = 1;
    for (double i = 2; i <= value; i++) {
        product *= i;
    }

    *result = product;
    return CALC_OK;
}

int64_t calc_greatest_common_divisor(int64_t left, int64_t right)
{
    int64_t a = calc_absolute(left);
    int64_t b = calc_absolute(right);
    while (b != 0) {
        int64_t rest = a % b;
        a = b;
        b = rest;
    }

    return a;
}

int64_t calc_least_common_multiple(int64_t left, int64_t right)
{
    if (left == 0 || right == 0) {
        return 0;
    }

    return calc_absolute(left / calc_greatest_common_divisor(left, right) * right);
}

CalcStatus calc_round(double value, int digits, double *result, CalcError *error)
{
    if (digits < 0 || digits > 15) {
        return calc_fail(error, "round to 0 to 15 digits");
    }

    double scale = pow(10, digits);
    double shifted = floor(fabs(value) * scale + 0.5) / scale;
    *result = value < 0 ? -shifted : shifted;
    return CALC_OK;
}

bool calc_is_prime(int64_t value)
{
    if (value < 2) {
        return false;
    }

    for (int64_t divisor = 2; divisor * divisor <= value; divisor++) {
        if (value % divisor == 0) {
            return false;
        }
    }

    return true;
}

int64_t calc_absolute(int64_t value)
{
    if (value < 0) {
        return -value;
    }

    return value;
}
