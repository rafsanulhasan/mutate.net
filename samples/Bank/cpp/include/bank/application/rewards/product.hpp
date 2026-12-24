#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::rewards {

/// The code of the Rewards product.
inline constexpr std::string_view product_code = "REW7";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{100'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 0;
inline constexpr int max_term = 0;

}  // namespace bank::application::rewards
