#include "bank/application/customers/validator.hpp"

#include <algorithm>
#include <string_view>

#include "bank/domain/text.hpp"

namespace bank::application::customers {
namespace {

bool is_sanctioned(std::string_view country) {
    return country == "XX" || country == "ZZ";
}

}  // namespace

Validator::Validator() {
    using Request = RegisterCustomer;
    rule_for([](const Request& r) { return !domain::trim(r.name).empty(); }, "name.required", "A name is required.");
    rule_for([](const Request& r) { return domain::length(r.name) <= 100; }, "name.length", "The name is too long.");
    rule_for([](const Request& r) { return r.country.size() == 2 && std::ranges::all_of(r.country, domain::is_capital); },
             "country.format", "Use a two-letter country code.");
    rule_for([](const Request& r) { return !is_sanctioned(r.country); }, "country.sanctioned",
             "The bank does not serve this country.");
    rule_for([](const Request& r) { return r.monthly_income >= domain::Amount{0}; }, "income.negative",
             "The income cannot be negative.");
    rule_for([](const Request& r) { return domain::year_of(r.date_of_birth) >= 1900; }, "dob.range",
             "The date of birth is not plausible.");
}

}  // namespace bank::application::customers
