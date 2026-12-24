#include "bank/infrastructure/services.hpp"

#include <chrono>
#include <functional>

namespace bank::infrastructure {

using domain::Rate;
using domain::rate_scale;

namespace {

/// What one unit of a currency is worth in euro; nothing for the euro itself and for unknown currencies.
std::optional<Rate> to_euro(std::string_view currency) {
    static const std::map<std::string, Rate, std::less<>> rates{
        {"USD", Rate{920'000}}, {"GBP", Rate{1'170'000}}, {"CHF", Rate{1'050'000}}, {"SEK", Rate{87'000}}, {"JPY", Rate{6'100}},
    };
    const auto found = rates.find(currency);
    if (found == rates.end()) {
        return std::nullopt;
    }

    return found->second;
}

}  // namespace

void NotificationSender::send(const domain::Uuid& customer_id, const std::string& name,
                              const std::map<std::string, std::string>& values) {
    const std::scoped_lock lock(mutex_);
    sent_.push_back({customer_id, name, values});
}

std::vector<Notification> NotificationSender::sent() const {
    const std::scoped_lock lock(mutex_);
    return sent_;
}

std::optional<Rate> ExchangeRates::rate(std::string_view from, std::string_view to) const {
    if (from == to) {
        return Rate{rate_scale};
    }

    const auto from_rate = to_euro(from);
    const auto to_rate = to_euro(to);
    if (to == "EUR" && from_rate) {
        return from_rate;
    }

    if (from == "EUR" && to_rate) {
        return Rate{domain::div_round(rate_scale * rate_scale, to_rate->units)};
    }

    if (from_rate && to_rate) {
        return Rate{domain::div_round(from_rate->units * rate_scale, to_rate->units)};
    }

    return std::nullopt;
}

domain::Moment Clock::now() const {
    if (fixed_now_) {
        return *fixed_now_;
    }

    return std::chrono::floor<std::chrono::milliseconds>(std::chrono::system_clock::now());
}

}  // namespace bank::infrastructure
