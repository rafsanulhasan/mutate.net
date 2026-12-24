#pragma once

#include <vector>

#include "bank/domain/amount.hpp"
#include "bank/domain/customer.hpp"

namespace bank::application::credit_card {

// The pricing and affordability limits of the product.
inline constexpr domain::Rate base_apr{149'000};  // 14.90 %
inline constexpr domain::Rate min_apr{99'000};  // 9.90 %
inline constexpr domain::Rate max_apr{249'000};  // 24.90 %
inline constexpr int long_term_months = 24;
inline constexpr domain::Rate max_debt_ratio{100'000};  // 10.00 %

/// One month of a repayment schedule.
struct AmortizationLine {
    int month = 0;
    domain::Amount payment;
    domain::Amount interest;
    domain::Amount principal;
    domain::Amount remaining;
};

/// Works out the pricing and affordability of the Credit Card product.
struct Calculator {
    /// Adds margins for the risk and a long term, within bounds.
    static domain::Rate apr(domain::RiskRating risk, int months);

    /// The level payment that pays off the principal, rounded to cents.
    static domain::Amount monthly_payment(domain::Amount principal, int months, domain::Rate annual_rate);

    /// What the loan costs over its term.
    static domain::Amount total_interest(domain::Amount principal, int months, domain::Rate annual_rate);

    /// Compares the payment with the income.
    static bool is_affordable(domain::Amount payment, domain::Amount monthly_income);

    /// Splits each payment in interest and principal; the last one pays off what remains.
    static std::vector<AmortizationLine> schedule(domain::Amount principal, int months, domain::Rate annual_rate);
};

}  // namespace bank::application::credit_card
