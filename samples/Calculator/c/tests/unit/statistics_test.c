#include "calculator/statistics.h"

#include "check.h"
#include "support.h"

TEST(sums_and_averages)
{
    static const double values[] = {1, 2, 3, 4};
    double result;
    CalcError error;
    CHECK_NUMBER(calc_sum(values, 4), 10);
    CHECK_NUMBER(calc_sum(NULL, 0), 0);
    CHECK_VALUE(calc_mean(values, 4, &result, &error), result, 2.5);
}

TEST(the_median_is_the_middle_or_the_mean_of_the_two_middle_values)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_median((double[]){5, 3, 1}, 3, &result, &error), result, 3);
    CHECK_VALUE(calc_median((double[]){9, 1, 3, 5}, 4, &result, &error), result, 4);
}

TEST(measures_spread)
{
    static const double values[] = {2, 4, 4, 4, 5, 5, 7, 9};
    double result;
    CalcError error;
    CHECK_VALUE(calc_variance(values, 8, &result, &error), result, 4);
    CHECK_VALUE(calc_standard_deviation(values, 8, &result, &error), result, 2);
}

TEST(finds_the_ends)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_smallest((double[]){2, -1, 4}, 3, &result, &error), result, -1);
    CHECK_VALUE(calc_largest((double[]){2, 4, -1}, 3, &result, &error), result, 4);
}

TEST(needs_values)
{
    double result;
    CalcError error;
    CHECK(calc_mean(NULL, 0, &result, &error) == CALC_FAILED);
    CHECK(calc_median(NULL, 0, &result, &error) == CALC_FAILED);
    CHECK(calc_variance(NULL, 0, &result, &error) == CALC_FAILED);
    CHECK(calc_smallest(NULL, 0, &result, &error) == CALC_FAILED);
    CHECK(calc_largest(NULL, 0, &result, &error) == CALC_FAILED);
}
