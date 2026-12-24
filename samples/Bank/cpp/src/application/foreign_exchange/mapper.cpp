#include "bank/application/foreign_exchange/mapper.hpp"

#include <algorithm>
#include <format>

#include "bank/application/foreign_exchange/product.hpp"
#include "bank/domain/text.hpp"

namespace bank::application::foreign_exchange {
namespace {

std::string term_of(int months) {
    if (months == 0) {
        return "open-ended";
    }

    if (months == 1) {
        return "1 month";
    }

    if (months < 12) {
        return std::format("{} months", months);
    }

    if (months % 12 == 0) {
        return std::format("{} years", months / 12);
    }

    return std::format("{} years {} months", months / 12, months % 12);
}

std::string status_of(const ProductContract& contract, domain::Date today) {
    if (contract.is_active_on(today)) {
        return "active";
    }

    return today < contract.starts_on ? "pending" : "ended";
}

}  // namespace

View to_view(const ProductContract& contract, domain::Date today) {
    return {
        .reference = std::format("{}-{}", product_code, domain::to_upper(contract.id.to_string().substr(0, 8))),
        .amount = to_grouped(contract.amount),
        .rate = to_percent(contract.rate),
        .tier = domain::to_lower(to_string(contract.tier)),
        .term = term_of(contract.term_months),
        .status = status_of(contract, today),
    };
}

std::vector<View> to_views(std::vector<ProductContract> contracts, domain::Date today) {
    std::ranges::stable_sort(contracts, [](const ProductContract& a, const ProductContract& b) {
        return a.amount != b.amount ? a.amount > b.amount : a.starts_on < b.starts_on;
    });

    std::vector<View> views;
    for (const ProductContract& contract : contracts) {
        views.push_back(to_view(contract, today));
    }

    return views;
}

}  // namespace bank::application::foreign_exchange
