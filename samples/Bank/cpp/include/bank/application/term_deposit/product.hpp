#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::term_deposit {

/// The code of the Term Deposit product.
inline constexpr std::string_view product_code = "TER11";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{2'000'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 3;
inline constexpr int max_term = 120;

}  // namespace bank::application::term_deposit
