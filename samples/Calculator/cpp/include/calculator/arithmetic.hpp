#pragma once

#include <cstdint>

namespace calculator {

/// The largest number whose factorial a double holds.
inline constexpr int largest_factorial = 170;

double divide(double left, double right);

/// The remainder, with the sign of the divisor.
double modulo(double left, double right);

double power(double value, double exponent);

/// The root of a number that is not negative.
double square_root(double value);

/// The logarithm of value in the given base.
double logarithm(double value, double base);

/// value! for whole numbers from 0 to largest_factorial.
double factorial(double value);

/// Rounds half away from zero.
double round(double value, int digits);

constexpr std::int64_t absolute(std::int64_t value) {
    return value < 0 ? -value : value;
}

/// The largest number that divides both.
constexpr std::int64_t greatest_common_divisor(std::int64_t left, std::int64_t right) {
    std::int64_t a = absolute(left);
    std::int64_t b = absolute(right);
    while (b != 0) {
        const std::int64_t rest = a % b;
        a = b;
        b = rest;
    }

    return a;
}

/// The smallest number both divide, or 0 if either is 0.
constexpr std::int64_t least_common_multiple(std::int64_t left, std::int64_t right) {
    if (left == 0 || right == 0) {
        return 0;
    }

    return absolute(left / greatest_common_divisor(left, right) * right);
}

constexpr bool is_prime(std::int64_t value) {
    if (value < 2) {
        return false;
    }

    for (std::int64_t divisor = 2; divisor * divisor <= value; divisor++) {
        if (value % divisor == 0) {
            return false;
        }
    }

    return true;
}

}  // namespace calculator
