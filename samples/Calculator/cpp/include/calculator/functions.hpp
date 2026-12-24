#pragma once

#include <string_view>
#include <vector>

namespace calculator {

/// Calls the function an expression names.
double call(std::string_view name, const std::vector<double>& arguments);

}  // namespace calculator
