#pragma once

#include <string>
#include <string_view>

#include "bank/domain/amount.hpp"
#include "bank/domain/date.hpp"
#include "bank/domain/uuid.hpp"

namespace bank::domain {

/// How closely a customer is watched, from low to high.
enum class RiskRating { low, medium, high, prohibited };

/// The part of the market a customer belongs to.
enum class Segment { retail, premier, business };

/// The terms a customer gets on a product.
enum class ProductTier { bronze, silver, gold };

std::string_view to_string(ProductTier tier);

/// A customer of the bank.
struct Customer {
    Uuid id;
    std::string name;
    Date date_of_birth;
    std::string country;
    RiskRating risk = RiskRating::low;
    Segment segment = Segment::retail;
    Amount monthly_income;

    /// Counts full years.
    int age_on(Date today) const;

    /// Whether the customer is 18 or older.
    bool is_adult_on(Date today) const { return age_on(today) >= 18; }

    /// The name, with a label for businesses.
    std::string display_name() const;
};

}  // namespace bank::domain
