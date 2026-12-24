#pragma once

#include <vector>

namespace calculator {

/// Adds the values up; no values make 0.
double sum(const std::vector<double>& values);

double mean(const std::vector<double>& values);

/// The middle value, or the mean of the two middle values.
double median(std::vector<double> values);

/// The variance of a whole population.
double variance(const std::vector<double>& values);

/// The standard deviation of a whole population.
double standard_deviation(const std::vector<double>& values);

double smallest(const std::vector<double>& values);

double largest(const std::vector<double>& values);

}  // namespace calculator
