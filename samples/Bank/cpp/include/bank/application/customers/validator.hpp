#pragma once

#include <string>

#include "bank/application/validation.hpp"
#include "bank/domain/customer.hpp"

namespace bank::application::customers {

/// A request to become a customer.
struct RegisterCustomer {
    std::string name;
    domain::Date date_of_birth;
    std::string country;
    domain::Segment segment = domain::Segment::retail;
    domain::Amount monthly_income;
};

/// Checks a registration.
class Validator : public application::Validator<RegisterCustomer> {
public:
    Validator();
};

}  // namespace bank::application::customers
