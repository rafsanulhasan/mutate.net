#include "calculator/arithmetic.h"

#include <math.h>

#include "check.h"
#include "support.h"

TEST(divides)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_divide(5, 2, &result, &error), result, 2.5);
    CHECK_FAILS(calc_divide(5, 0, &result, &error), error, "cannot divide by zero");
}

TEST(the_remainder_has_the_sign_of_the_divisor)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_modulo(7, 3, &result, &error), result, 1);
    CHECK_VALUE(calc_modulo(7, -3, &result, &error), result, -2);
    CHECK(calc_modulo(7, 0, &result, &error) == CALC_FAILED);
}

TEST(raises_to_a_power)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_power(2, 10, &result, &error), result, 1024);
    CHECK_VALUE(calc_power(0, 2, &result, &error), result, 0);
    CHECK_VALUE(calc_power(0, 0, &result, &error), result, 1);
    CHECK_FAILS(calc_power(0, -1, &result, &error), error, "cannot divide by zero");
    CHECK_FAILS(calc_power(-8, 0.5, &result, &error), error, "the power is not a real number");
}

TEST(takes_roots)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_square_root(9, &result, &error), result, 3);
    CHECK_VALUE(calc_square_root(0, &result, &error), result, 0);
    CHECK(calc_square_root(-1, &result, &error) == CALC_FAILED);
}

TEST(takes_logarithms)
{
    double result;
    CalcError error;
    REQUIRE(calc_logarithm(32, 2, &result, &error) == CALC_OK);
    CHECK(close_to(result, 5));
    REQUIRE(calc_logarithm(2, 0.5, &result, &error) == CALC_OK);
    CHECK(close_to(result, -1));
}

TEST(some_logarithms_are_not_defined)
{
    static const struct {
        double value;
        double base;
    } cases[] = {{0, 10}, {-1, 10}, {5, 0}, {5, -2}, {5, 1}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        double result;
        CalcError error;
        CHECK(calc_logarithm(cases[i].value, cases[i].base, &result, &error) == CALC_FAILED);
    }
}

TEST(takes_factorials)
{
    static const struct {
        double value;
        double want;
    } cases[] = {{0, 1}, {1, 1}, {5, 120}, {10, 3628800}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        double result;
        CalcError error;
        CHECK_VALUE(calc_factorial(cases[i].value, &result, &error), result, cases[i].want);
    }
}

TEST(the_factorial_needs_a_whole_number_in_range)
{
    double result;
    CalcError error;
    REQUIRE(calc_factorial(170, &result, &error) == CALC_OK);
    CHECK(isfinite(result));

    static const double wrong[] = {171, -1, 2.5};
    for (size_t i = 0; i < COUNT_OF(wrong); i++) {
        CHECK(calc_factorial(wrong[i], &result, &error) == CALC_FAILED);
    }
}

TEST(finds_the_greatest_common_divisor)
{
    CHECK_INT(calc_greatest_common_divisor(12, 18), 6);
    CHECK_INT(calc_greatest_common_divisor(-12, 18), 6);
    CHECK_INT(calc_greatest_common_divisor(17, 5), 1);
    CHECK_INT(calc_greatest_common_divisor(0, 4), 4);
    CHECK_INT(calc_greatest_common_divisor(4, 0), 4);
}

TEST(finds_the_least_common_multiple)
{
    CHECK_INT(calc_least_common_multiple(4, 6), 12);
    CHECK_INT(calc_least_common_multiple(-4, 6), 12);
    CHECK_INT(calc_least_common_multiple(0, 6), 0);
    CHECK_INT(calc_least_common_multiple(6, 0), 0);
}

TEST(rounds_half_away_from_zero)
{
    static const struct {
        double value;
        int digits;
        double want;
    } cases[] = {{2.5, 0, 3}, {-2.5, 0, -3}, {2.4, 0, 2}, {1.25, 1, 1.3}, {1234.5678, 2, 1234.57}, {0, 3, 0}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        double result;
        CalcError error;
        REQUIRE(calc_round(cases[i].value, cases[i].digits, &result, &error) == CALC_OK);
        CHECK(close_to(result, cases[i].want));
    }
}

TEST(rounds_to_0_to_15_digits)
{
    double result;
    CalcError error;
    CHECK_VALUE(calc_round(1, 15, &result, &error), result, 1);
    CHECK(calc_round(1, -1, &result, &error) == CALC_FAILED);
    CHECK(calc_round(1, 16, &result, &error) == CALC_FAILED);
}

TEST(knows_primes)
{
    CHECK(!calc_is_prime(-3));
    CHECK(!calc_is_prime(1));
    CHECK(calc_is_prime(2));
    CHECK(calc_is_prime(3));
    CHECK(!calc_is_prime(4));
    CHECK(!calc_is_prime(9));
    CHECK(calc_is_prime(97));
}
