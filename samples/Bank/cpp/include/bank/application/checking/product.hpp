#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::checking {

/// The code of the Checking product.
inline constexpr std::string_view product_code = "CHE8";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{250'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 0;
inline constexpr int max_term = 0;

}  // namespace bank::application::checking
