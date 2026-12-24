#pragma once

#include <vector>

#include "bank/domain/amount.hpp"
#include "bank/domain/customer.hpp"

namespace bank::application::personal_loan {

// The pricing and affordability limits of the product.
inline constexpr domain::Rate base_apr{69'000};  // 6.90 %
inline constexpr domain::Rate min_apr{45'000};  // 4.50 %
inline constexpr domain::Rate max_apr{160'000};  // 16.00 %
inline constexpr int long_term_months = 60;
inline constexpr domain::Rate max_debt_ratio{250'000};  // 25.00 %

/// One month of a repayment schedule.
struct AmortizationLine {
    int month = 0;
    domain::Amount payment;
    domain::Amount interest;
    domain::Amount principal;
    domain::Amount remaining;
};

/// Works out the pricing and affordability of the Personal Loan product.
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

}  // namespace bank::application::personal_loan
