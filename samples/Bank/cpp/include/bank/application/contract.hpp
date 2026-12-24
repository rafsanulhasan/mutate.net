#pragma once

#include <string>

#include "bank/domain/amount.hpp"
#include "bank/domain/customer.hpp"
#include "bank/domain/date.hpp"
#include "bank/domain/uuid.hpp"

namespace bank::application {

/// A request for a product.
struct ProductRequest {
    domain::Uuid customer_id;
    domain::Amount amount;
    int term_months = 0;
    std::string currency;
    std::string purpose;
};

/// A product held by a customer, kept by the product's own repository.
struct ProductContract {
    domain::Uuid id;
    domain::Uuid customer_id;
    domain::Uuid account_id;
    std::string product;
    domain::Amount amount;
    int term_months = 0;
    domain::Rate rate;
    domain::ProductTier tier = domain::ProductTier::bronze;
    domain::Date starts_on;

    /// The first day after the term; a contract without a term does not end.
    domain::Date ends_on() const;

    /// Whether a day is within the term.
    bool is_active_on(domain::Date day) const { return day >= starts_on && day < ends_on(); }
};

/// What month-end processing booked for one product.
struct MonthEndResult {
    std::string product;
    int contracts = 0;
    domain::Amount credited{};
    domain::Amount charged{};

    /// What the customers gained.
    domain::Amount net() const { return credited - charged; }
};

}  // namespace bank::application
