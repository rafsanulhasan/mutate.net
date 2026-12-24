#pragma once

#include <vector>

#include "bank/domain/amount.hpp"

namespace bank::application::checking {

// The interest and fees of the product.
inline constexpr domain::Rate base_rate{1'000};  // 0.10 %
inline constexpr domain::Rate rate_cap{5'000};  // 0.50 %
inline constexpr domain::Amount monthly_fee{7'50};
inline constexpr domain::Amount minimum_balance{500'00};
inline constexpr int free_transactions = 20;
inline constexpr domain::Amount per_transaction_fee{10};
inline constexpr domain::Amount fee_cap{25'00};

/// Works out the interest and fees of the Checking product.
struct Calculator {
    /// Follows the balance and how long the contract has run.
    static domain::Rate annual_rate(domain::Amount balance, int tenure_months);

    /// The interest of one month, rounded to cents.
    static domain::Amount monthly_interest(domain::Amount balance, int tenure_months);

    /// Charges low balances and extra transactions, up to the cap.
    static domain::Amount fee(domain::Amount balance, int transactions);

    /// The balance after some months of interest and fees, without transactions.
    static domain::Amount project(domain::Amount balance, int months, int tenure_months);

    /// The interest of each month on an unchanged balance.
    static std::vector<domain::Amount> interest_schedule(domain::Amount balance, int months, int tenure_months);
};

}  // namespace bank::application::checking
