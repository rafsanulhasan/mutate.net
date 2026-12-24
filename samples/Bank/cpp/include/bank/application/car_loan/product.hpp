#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::car_loan {

/// The code of the Car Loan product.
inline constexpr std::string_view product_code = "CAR7";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{120'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 12;
inline constexpr int max_term = 84;

}  // namespace bank::application::car_loan
