#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::credit_card {

/// The code of the Credit Card product.
inline constexpr std::string_view product_code = "CRE10";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{25'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 1;
inline constexpr int max_term = 36;

}  // namespace bank::application::credit_card
