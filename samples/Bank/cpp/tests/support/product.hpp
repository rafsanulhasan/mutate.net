#pragma once

#include <map>
#include <memory>
#include <string>
#include <vector>

#include "fixture.hpp"

namespace bank::testing {

/// One product through its public services, so that a journey can be told once and run for all twelve.
class Product {
public:
    virtual ~Product() = default;
    virtual domain::Result<application::ProductContract> open(const application::ProductRequest& request) = 0;
    virtual domain::Amount portfolio() const = 0;
    virtual std::map<domain::ProductTier, int> tier_mix() const = 0;
    virtual application::MonthEndResult apply_month_end(domain::Date month_end) = 0;

    /// The contracts as customers see them, a line each.
    virtual std::vector<std::string> show(domain::Date today, const std::vector<application::ProductContract>& contracts) const = 0;
};

/// The codes of the twelve products.
const std::vector<std::string>& product_codes();

/// Finds a product of the bank by its code.
std::unique_ptr<Product> product_for(const std::string& code, Bank& bank);

}  // namespace bank::testing
