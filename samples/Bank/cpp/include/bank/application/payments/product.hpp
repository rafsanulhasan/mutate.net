#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::payments {

/// The code of the Payments product.
inline constexpr std::string_view product_code = "PAY8";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{500'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 0;
inline constexpr int max_term = 0;

}  // namespace bank::application::payments
