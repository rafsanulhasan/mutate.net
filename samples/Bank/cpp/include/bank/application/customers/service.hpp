#pragma once

#include "bank/application/customers/validator.hpp"
#include "bank/application/ports.hpp"
#include "bank/domain/result.hpp"

namespace bank::application::customers {

/// Adds up points for the country, the segment and the income.
domain::RiskRating initial_risk(const RegisterCustomer& request);

/// Registers customers and keeps their risk rating.
class Service {
public:
    Service(CustomerRepository& customers, const AccountRepository& accounts, const Clock& clock);

    /// Stores a new customer with an initial risk rating.
    domain::Result<domain::Customer> register_customer(const RegisterCustomer& request);

    /// Raises the rating of deeply overdrawn customers and lowers that of customers in good standing.
    domain::Result<domain::Customer> review_risk(const domain::Uuid& customer_id);

private:
    CustomerRepository& customers_;
    const AccountRepository& accounts_;
    const Clock& clock_;
    Validator validator_;
};

}  // namespace bank::application::customers
