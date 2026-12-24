#ifndef CALCULATOR_STATISTICS_H
#define CALCULATOR_STATISTICS_H

#include <stddef.h>

#include "calculator/error.h"

// Adds the values up; no values make 0.
double calc_sum(const double *values, size_t count);

CalcStatus calc_mean(const double *values, size_t count, double *result, CalcError *error);

// The middle value, or the mean of the two middle values.
CalcStatus calc_median(const double *values, size_t count, double *result, CalcError *error);

// The variance of a whole population.
CalcStatus calc_variance(const double *values, size_t count, double *result, CalcError *error);

// The standard deviation of a whole population.
CalcStatus calc_standard_deviation(const double *values, size_t count, double *result, CalcError *error);

CalcStatus calc_smallest(const double *values, size_t count, double *result, CalcError *error);

CalcStatus calc_largest(const double *values, size_t count, double *result, CalcError *error);

#endif
