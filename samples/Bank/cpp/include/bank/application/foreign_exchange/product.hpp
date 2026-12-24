#pragma once

#include <string_view>

#include "bank/domain/amount.hpp"

namespace bank::application::foreign_exchange {

/// The code of the Foreign Exchange product.
inline constexpr std::string_view product_code = "FOR15";

/// The largest amount of a contract.
inline constexpr domain::Amount max_amount{1'000'000'00};

// The terms of a contract, in months.
inline constexpr int min_term = 0;
inline constexpr int max_term = 0;

}  // namespace bank::application::foreign_exchange
