#include "product.hpp"

#include <format>
#include <stdexcept>

#include "bank/application/car_loan/mapper.hpp"
#include "bank/application/checking/mapper.hpp"
#include "bank/application/compliance/mapper.hpp"
#include "bank/application/credit_card/mapper.hpp"
#include "bank/application/foreign_exchange/mapper.hpp"
#include "bank/application/fraud/mapper.hpp"
#include "bank/application/mortgage/mapper.hpp"
#include "bank/application/payments/mapper.hpp"
#include "bank/application/personal_loan/mapper.hpp"
#include "bank/application/rewards/mapper.hpp"
#include "bank/application/savings/mapper.hpp"
#include "bank/application/term_deposit/mapper.hpp"

namespace bank::testing {
namespace {

using application::ProductContract;
using domain::Date;

/// Every product has a service and a mapper of its own, with the same members.
template <class Service, class ToViews>
class ProductOf final : public Product {
public:
    ProductOf(Service& service, ToViews to_views) : service_(service), to_views_(to_views) {}

    domain::Result<ProductContract> open(const application::ProductRequest& request) override { return service_.open(request); }

    domain::Amount portfolio() const override { return service_.portfolio(); }

    std::map<domain::ProductTier, int> tier_mix() const override { return service_.tier_mix(); }

    application::MonthEndResult apply_month_end(Date month_end) override { return service_.apply_month_end(month_end); }

    std::vector<std::string> show(Date today, const std::vector<ProductContract>& contracts) const override {
        std::vector<std::string> lines;
        for (const auto& view : to_views_(contracts, today)) {
            lines.push_back(std::format("{} | {} | {} | {} | {} | {}", view.reference, view.amount, view.rate, view.tier, view.term,
                                        view.status));
        }

        return lines;
    }

private:
    Service& service_;
    ToViews to_views_;
};

template <class Service, class ToViews>
std::unique_ptr<Product> make_product(Service& service, ToViews to_views) {
    return std::make_unique<ProductOf<Service, ToViews>>(service, to_views);
}

}  // namespace

const std::vector<std::string>& product_codes() {
    static const std::vector<std::string> codes{"SAV7", "CHE8",  "TER11", "REW7", "MOR8",  "PER12",
                                                "CAR7", "CRE10", "PAY8",  "FRA5", "FOR15", "COM10"};
    return codes;
}

std::unique_ptr<Product> product_for(const std::string& code, Bank& bank) {
    if (code == application::savings::product_code) {
        return make_product(bank.savings, application::savings::to_views);
    }

    if (code == application::checking::product_code) {
        return make_product(bank.checking, application::checking::to_views);
    }

    if (code == application::term_deposit::product_code) {
        return make_product(bank.term_deposit, application::term_deposit::to_views);
    }

    if (code == application::rewards::product_code) {
        return make_product(bank.rewards, application::rewards::to_views);
    }

    if (code == application::mortgage::product_code) {
        return make_product(bank.mortgage, application::mortgage::to_views);
    }

    if (code == application::personal_loan::product_code) {
        return make_product(bank.personal_loan, application::personal_loan::to_views);
    }

    if (code == application::car_loan::product_code) {
        return make_product(bank.car_loan, application::car_loan::to_views);
    }

    if (code == application::credit_card::product_code) {
        return make_product(bank.credit_card, application::credit_card::to_views);
    }

    if (code == application::payments::product_code) {
        return make_product(bank.payments, application::payments::to_views);
    }

    if (code == application::fraud::product_code) {
        return make_product(bank.fraud, application::fraud::to_views);
    }

    if (code == application::foreign_exchange::product_code) {
        return make_product(bank.foreign_exchange, application::foreign_exchange::to_views);
    }

    if (code == application::compliance::product_code) {
        return make_product(bank.compliance, application::compliance::to_views);
    }

    throw std::invalid_argument("no product " + code);
}

}  // namespace bank::testing
