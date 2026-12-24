#pragma once

#include "bank/domain/customer.hpp"

namespace bank::domain::products {

/// Who may hold a Foreign Exchange product, and on which terms.
struct ForeignExchangePolicy {
    static constexpr int min_age = 18;
    static constexpr int max_age = 120;

    /// Whether the customer may hold the product.
    static bool is_eligible(const Customer& customer, Date today);

    /// The tier the customer gets for an amount.
    static ProductTier tier_for(const Customer& customer, Amount amount);

    /// The advantage in rate of a tier.
    static Rate tier_discount(ProductTier tier);

    /// Whether someone has to look at the request.
    static bool needs_manual_review(const Customer& customer, Amount amount);
};

}  // namespace bank::domain::products
