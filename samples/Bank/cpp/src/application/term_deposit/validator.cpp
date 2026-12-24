#include "bank/application/term_deposit/validator.hpp"

#include <format>

#include "bank/application/term_deposit/product.hpp"
#include "bank/domain/currencies.hpp"
#include "bank/domain/text.hpp"

namespace bank::application::term_deposit {

Validator::Validator() {
    using Request = ProductRequest;
    rule_for([](const Request& r) { return r.customer_id != domain::Uuid{}; }, "customer.required", "A customer is required.");
    rule_for([](const Request& r) { return r.amount > domain::Amount{0}; }, "amount.positive", "The amount must be positive.");
    rule_for([](const Request& r) { return r.amount <= max_amount; }, "amount.max",
             std::format("The amount may not exceed {}.", max_amount.units / 100));
    rule_for([](const Request& r) { return r.term_months >= min_term && r.term_months <= max_term; }, "term.range",
             std::format("The term must be {} to {} months.", min_term, max_term));
    rule_for([](const Request& r) { return domain::is_supported_currency(r.currency); }, "currency.unsupported",
             "The currency is not supported.");
    rule_for([](const Request& r) { return domain::length(r.purpose) <= 200; }, "purpose.length", "The purpose is too long.");
}

}  // namespace bank::application::term_deposit
