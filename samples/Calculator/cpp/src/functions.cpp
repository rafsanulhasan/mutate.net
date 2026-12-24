#include "calculator/functions.hpp"

#include <cmath>
#include <cstddef>
#include <cstdint>
#include <format>
#include <limits>
#include <numbers>

#include "calculator/arithmetic.hpp"
#include "calculator/error.hpp"
#include "calculator/statistics.hpp"

namespace calculator {
namespace {

/// The least and most arguments a function takes.
struct ArgumentCount {
    std::size_t least;
    std::size_t most;
};

ArgumentCount argument_count(std::string_view name) {
    if (name == "sqrt" || name == "abs" || name == "sin" || name == "cos" || name == "tan" || name == "ln") {
        return {1, 1};
    }

    if (name == "log" || name == "round") {
        return {1, 2};
    }

    if (name == "gcd" || name == "lcm") {
        return {2, 2};
    }

    return {0, std::numeric_limits<std::size_t>::max()};
}

std::int64_t whole(double value) {
    return static_cast<std::int64_t>(value);
}

}  // namespace

double call(std::string_view name, const std::vector<double>& arguments) {
    const auto [least, most] = argument_count(name);
    if (arguments.size() < least || arguments.size() > most) {
        throw Error(std::format("wrong number of arguments for '{}'", name));
    }

    if (name == "sqrt") {
        return square_root(arguments[0]);
    }

    if (name == "abs") {
        return std::abs(arguments[0]);
    }

    if (name == "sin") {
        return std::sin(arguments[0]);
    }

    if (name == "cos") {
        return std::cos(arguments[0]);
    }

    if (name == "tan") {
        return std::tan(arguments[0]);
    }

    if (name == "ln") {
        return logarithm(arguments[0], std::numbers::e);
    }

    if (name == "log") {
        return logarithm(arguments[0], arguments.size() == 2 ? arguments[1] : 10);
    }

    if (name == "round") {
        return round(arguments[0], arguments.size() == 2 ? static_cast<int>(arguments[1]) : 0);
    }

    if (name == "gcd") {
        return static_cast<double>(greatest_common_divisor(whole(arguments[0]), whole(arguments[1])));
    }

    if (name == "lcm") {
        return static_cast<double>(least_common_multiple(whole(arguments[0]), whole(arguments[1])));
    }

    if (name == "sum") {
        return sum(arguments);
    }

    if (name == "mean") {
        return mean(arguments);
    }

    if (name == "median") {
        return median(arguments);
    }

    if (name == "stdev") {
        return standard_deviation(arguments);
    }

    if (name == "min") {
        return smallest(arguments);
    }

    if (name == "max") {
        return largest(arguments);
    }

    throw Error(std::format("unknown function '{}'", name));
}

}  // namespace calculator
