#include "bank/application/reporting/service.hpp"

#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <stdexcept>
#include <utility>

namespace bank::application::reporting {

using domain::Amount;
using domain::Rate;
using domain::RiskRating;
using domain::Uuid;

Service::Service(std::vector<const ContractRepository*> stores, const CustomerRepository& customers, const Clock& clock)
    : stores_(std::move(stores)), customers_(customers), clock_(clock) {}

std::vector<ExposureLine> Service::exposure() const {
    auto stores = stores_;
    std::ranges::stable_sort(stores, {}, &ContractRepository::product);

    const domain::Date today = clock_.today();
    std::vector<ExposureLine> lines;
    for (const ContractRepository* store : stores) {
        ExposureLine line{.product = store->product()};
        std::int64_t weighted = 0;
        for (const ProductContract& contract : store->all()) {
            if (contract.is_active_on(today)) {
                line.contracts++;
                line.amount += contract.amount;
                weighted += contract.rate.units * contract.amount.units;
            }
        }

        if (line.contracts == 0) {
            continue;
        }

        if (line.amount != Amount{0}) {
            line.average_rate = Rate{domain::div_round(weighted, line.amount.units * 100) * 100};
        }

        lines.push_back(line);
    }

    return lines;
}

std::map<RiskRating, Amount> Service::exposure_by_risk() const {
    std::map<Uuid, RiskRating> risk;
    for (const domain::Customer& customer : customers_.all()) {
        risk[customer.id] = customer.risk;
    }

    std::map<RiskRating, Amount> totals;
    for (const ContractRepository* store : stores_) {
        for (const ProductContract& contract : store->all()) {
            const auto found = risk.find(contract.customer_id);
            totals[found != risk.end() ? found->second : RiskRating::high] += contract.amount;
        }
    }

    return totals;
}

std::vector<CustomerExposure> Service::top_customers(int count) const {
    if (count <= 0) {
        throw std::invalid_argument("the count must be positive");
    }

    std::map<Uuid, Amount> amounts;
    for (const ContractRepository* store : stores_) {
        for (const ProductContract& contract : store->all()) {
            amounts[contract.customer_id] += contract.amount;
        }
    }

    std::vector<CustomerExposure> top;
    for (const auto& [id, amount] : amounts) {
        top.push_back({id, amount});
    }

    // The map is in the order of the ids, which stays the order of equal amounts.
    std::ranges::stable_sort(top, [](const CustomerExposure& a, const CustomerExposure& b) { return a.amount > b.amount; });
    top.resize(std::min(static_cast<std::size_t>(count), top.size()));
    return top;
}

}  // namespace bank::application::reporting
