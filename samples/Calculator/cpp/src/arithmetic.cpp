#include "calculator/arithmetic.hpp"

#include <cmath>
#include <format>

#include "calculator/error.hpp"

namespace calculator {

double divide(double left, double right) {
    if (right == 0) {
        throw Error("cannot divide by zero");
    }

    return left / right;
}

double modulo(double left, double right) {
    if (right == 0) {
        throw Error("cannot divide by zero");
    }

    return left - right * std::floor(left / right);
}

double power(double value, double exponent) {
    if (value == 0 && exponent < 0) {
        throw Error("cannot divide by zero");
    }

    const double result = std::pow(value, exponent);
    if (std::isnan(result)) {
        throw Error("the power is not a real number");
    }

    return result;
}

double square_root(double value) {
    if (value < 0) {
        throw Error("the root of a negative number is not real");
    }

    return std::sqrt(value);
}

double logarithm(double value, double base) {
    if (value <= 0 || base <= 0 || base == 1) {
        throw Error("the logarithm is not defined");
    }

    return std::log(value) / std::log(base);
}

double factorial(double value) {
    if (value < 0 || value != std::floor(value) || value > largest_factorial) {
        throw Error(std::format("the factorial needs a whole number from 0 to {}", largest_factorial));
    }

    double result = 1;
    for (int i = 2; i <= value; i++) {
        result *= i;
    }

    return result;
}

double round(double value, int digits) {
    if (digits < 0 || digits > 15) {
        throw Error("round to 0 to 15 digits");
    }

    const double scale = std::pow(10, digits);
    const double shifted = std::floor(std::abs(value) * scale + 0.5) / scale;
    return value < 0 ? -shifted : shifted;
}

}  // namespace calculator
