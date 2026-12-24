#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::personal_loan {

/// The code of the Personal Loan product.
inline constexpr std::string_view product_code = "PER12";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{75'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 6;
inline constexpr int max_term = 96;

}  // namespace bank::application::personal_loan
