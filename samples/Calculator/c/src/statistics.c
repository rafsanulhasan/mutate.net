#include "calculator/statistics.h"

#include <math.h>
#include <stdlib.h>

#include "memory.h"

static CalcStatus require_values(size_t count, CalcError *error)
{
    if (count == 0) {
        return calc_fail(error, "at least one value is needed");
    }

    return CALC_OK;
}

static int compare_numbers(const void *left, const void *right)
{
    double a = *(const double *)left;
    double b = *(const double *)right;
    return (a > b) - (a < b);
}

double calc_sum(const double *values, size_t count)
{
    double total = 0;
    for (size_t i = 0; i < count; i++) {
        total += values[i];
    }

    return total;
}

CalcStatus calc_mean(const double *values, size_t count, double *result, CalcError *error)
{
    if (require_values(count, error) != CALC_OK) {
        return CALC_FAILED;
    }

    *result = calc_sum(values, count) / (double)count;
    return CALC_OK;
}

CalcStatus calc_median(const double *values, size_t count, double *result, CalcError *error)
{
    if (require_values(count, error) != CALC_OK) {
        return CALC_FAILED;
    }

    double *sorted = copy_items(values, count, sizeof *values);
    qsort(sorted, count, sizeof *sorted, compare_numbers);
    size_t middle = count / 2;
    if (count % 2 == 1) {
        *result = sorted[middle];
    } else {
        *result = (sorted[middle - 1] + sorted[middle]) / 2;
    }

    free(sorted);
    return CALC_OK;
}

CalcStatus calc_variance(const double *values, size_t count, double *result, CalcError *error)
{
    double mean;
    if (calc_mean(values, count, &mean, error) != CALC_OK) {
        return CALC_FAILED;
    }

    double total = 0;
    for (size_t i = 0; i < count; i++) {
        total += (values[i] - mean) * (values[i] - mean);
    }

    *result = total / (double)count;
    return CALC_OK;
}

CalcStatus calc_standard_deviation(const double *values, size_t count, double *result, CalcError *error)
{
    double variance;
    if (calc_variance(values, count, &variance, error) != CALC_OK) {
        return CALC_FAILED;
    }

    *result = sqrt(variance);
    return CALC_OK;
}

CalcStatus calc_smallest(const double *values, size_t count, double *result, CalcError *error)
{
    if (require_values(count, error) != CALC_OK) {
        return CALC_FAILED;
    }

    double smallest = values[0];
    for (size_t i = 0; i < count; i++) {
        if (values[i] < smallest) {
            smallest = values[i];
        }
    }

    *result = smallest;
    return CALC_OK;
}

CalcStatus calc_largest(const double *values, size_t count, double *result, CalcError *error)
{
    if (require_values(count, error) != CALC_OK) {
        return CALC_FAILED;
    }

    double largest = values[0];
    for (size_t i = 0; i < count; i++) {
        if (values[i] > largest) {
            largest = values[i];
        }
    }

    *result = largest;
    return CALC_OK;
}
