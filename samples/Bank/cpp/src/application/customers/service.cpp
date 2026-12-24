#include "bank/application/customers/service.hpp"

#include <algorithm>
#include <array>
#include <string_view>

#include "bank/domain/text.hpp"

namespace bank::application::customers {
namespace {

constexpr std::array<std::string_view, 4> low_risk_countries{"NL", "BE", "DE", "LU"};

}  // namespace

using domain::Amount;
using domain::Customer;
using domain::Error;
using domain::Result;
using domain::RiskRating;

RiskRating initial_risk(const RegisterCustomer& request) {
    int points = 0;
    if (std::ranges::find(low_risk_countries, request.country) == low_risk_countries.end()) {
        points += 2;
    }

    if (request.segment == domain::Segment::business) {
        points++;
    }

    if (request.monthly_income == Amount{0}) {
        points++;
    } else if (request.monthly_income > Amount{50'000'00}) {
        points += 2;
    }

    switch (points) {
        case 0:
            return RiskRating::low;
        case 1:
        case 2:
            return RiskRating::medium;
        default:
            return RiskRating::high;
    }
}

Service::Service(CustomerRepository& customers, const AccountRepository& accounts, const Clock& clock)
    : customers_(customers), accounts_(accounts), clock_(clock) {}

Result<Customer> Service::register_customer(const RegisterCustomer& request) {
    if (domain::Errors errors = validator_.validate(request); !errors.empty()) {
        return errors;
    }

    if (request.date_of_birth > clock_.today()) {
        return Error{"dob.future", "The date of birth is in the future."};
    }

    Customer customer{
        .id = domain::Uuid::random(),
        .name = domain::trim(request.name),
        .date_of_birth = request.date_of_birth,
        .country = request.country,
        .risk = initial_risk(request),
        .segment = request.segment,
        .monthly_income = request.monthly_income,
    };
    customers_.add(customer);
    return customer;
}

Result<Customer> Service::review_risk(const domain::Uuid& customer_id) {
    auto customer = customers_.get(customer_id);
    if (!customer) {
        return Error::not_found("customer");
    }

    const auto held = accounts_.by_customer(customer_id);
    Amount overdrawn;
    for (const auto& account : held) {
        if (account->balance() < Amount{0}) {
            overdrawn += -account->balance();
        }
    }

    if (overdrawn > customer->monthly_income * 3 && customer->risk < RiskRating::high) {
        customer->risk = customer->risk == RiskRating::low ? RiskRating::medium : RiskRating::high;
    } else if (overdrawn == Amount{0} && held.size() >= 2 && customer->risk == RiskRating::medium) {
        customer->risk = RiskRating::low;
    }

    customers_.update(*customer);
    return *customer;
}

}  // namespace bank::application::customers
