#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::mortgage {

/// The code of the Mortgage product.
inline constexpr std::string_view product_code = "MOR8";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{1'500'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 60;
inline constexpr int max_term = 360;

}  // namespace bank::application::mortgage
