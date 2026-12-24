#include "calculator/statistics.hpp"

#include <algorithm>
#include <cmath>
#include <cstddef>

#include "calculator/error.hpp"

namespace calculator {
namespace {

void require_values(const std::vector<double>& values) {
    if (values.empty()) {
        throw Error("at least one value is needed");
    }
}

}  // namespace

double sum(const std::vector<double>& values) {
    double total = 0;
    for (const double value : values) {
        total += value;
    }

    return total;
}

double mean(const std::vector<double>& values) {
    require_values(values);
    return sum(values) / static_cast<double>(values.size());
}

double median(std::vector<double> values) {
    require_values(values);
    std::ranges::sort(values);
    const std::size_t middle = values.size() / 2;
    if (values.size() % 2 == 1) {
        return values[middle];
    }

    return (values[middle - 1] + values[middle]) / 2;
}

double variance(const std::vector<double>& values) {
    const double average = mean(values);
    double total = 0;
    for (const double value : values) {
        total += (value - average) * (value - average);
    }

    return total / static_cast<double>(values.size());
}

double standard_deviation(const std::vector<double>& values) {
    return std::sqrt(variance(values));
}

double smallest(const std::vector<double>& values) {
    require_values(values);
    double result = values[0];
    for (const double value : values) {
        if (value < result) {
            result = value;
        }
    }

    return result;
}

double largest(const std::vector<double>& values) {
    require_values(values);
    double result = values[0];
    for (const double value : values) {
        if (value > result) {
            result = value;
        }
    }

    return result;
}

}  // namespace calculator
