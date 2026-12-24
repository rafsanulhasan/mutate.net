#pragma once

#include <map>
#include <string>
#include <vector>

#include "bank/application/ports.hpp"

namespace bank::application::reporting {

/// The active contracts of one product.
struct ExposureLine {
    std::string product;
    int contracts = 0;
    domain::Amount amount{};
    domain::Rate average_rate{};
};

/// What one customer holds in contracts.
struct CustomerExposure {
    domain::Uuid customer_id;
    domain::Amount amount;
};

/// Works out portfolio figures across products, for management reports.
class Service {
public:
    /// The stores hold the contracts of every product.
    Service(std::vector<const ContractRepository*> stores, const CustomerRepository& customers, const Clock& clock);

    /// Adds up the active contracts by product, with their average rate to 4 decimals.
    std::vector<ExposureLine> exposure() const;

    /// Adds up the contracts by the rating of their customer; an unknown customer counts as high risk.
    std::map<domain::RiskRating, domain::Amount> exposure_by_risk() const;

    /// The customers with the largest contracts, the largest first. Throws std::invalid_argument unless count is positive.
    std::vector<CustomerExposure> top_customers(int count) const;

private:
    std::vector<const ContractRepository*> stores_;
    const CustomerRepository& customers_;
    const Clock& clock_;
};

}  // namespace bank::application::reporting
