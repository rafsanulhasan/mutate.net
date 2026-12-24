#ifndef CALCULATOR_ARITHMETIC_H
#define CALCULATOR_ARITHMETIC_H

#include <stdbool.h>
#include <stdint.h>

#include "calculator/error.h"

// The largest number whose factorial a double holds.
#define LARGEST_FACTORIAL 170

CalcStatus calc_divide(double left, double right, double *result, CalcError *error);

// The remainder, with the sign of the divisor.
CalcStatus calc_modulo(double left, double right, double *result, CalcError *error);

CalcStatus calc_power(double value, double exponent, double *result, CalcError *error);

// The root of a number that is not negative.
CalcStatus calc_square_root(double value, double *result, CalcError *error);

// The logarithm of value in the given base.
CalcStatus calc_logarithm(double value, double base, double *result, CalcError *error);

// value! for whole numbers from 0 to LARGEST_FACTORIAL.
CalcStatus calc_factorial(double value, double *result, CalcError *error);

// The largest number that divides both.
int64_t calc_greatest_common_divisor(int64_t left, int64_t right);

// The smallest number both divide, or 0 if either is 0.
int64_t calc_least_common_multiple(int64_t left, int64_t right);

// Rounds half away from zero.
CalcStatus calc_round(double value, int digits, double *result, CalcError *error);

bool calc_is_prime(int64_t value);

// The number without its sign.
int64_t calc_absolute(int64_t value);

#endif
