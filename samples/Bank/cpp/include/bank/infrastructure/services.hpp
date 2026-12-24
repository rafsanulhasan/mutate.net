#pragma once

#include <map>
#include <mutex>
#include <string>
#include <vector>

#include "bank/application/ports.hpp"
#include "bank/infrastructure/options.hpp"

namespace bank::infrastructure {

/// A message sent to a customer.
struct Notification {
    domain::Uuid customer_id;
    std::string name;
    std::map<std::string, std::string> values;
};

/// Keeps sent notifications, so tests and the back office can read them.
class NotificationSender final : public application::NotificationSender {
public:
    void send(const domain::Uuid& customer_id, const std::string& name, const std::map<std::string, std::string>& values) override;

    /// The notifications, the oldest first.
    std::vector<Notification> sent() const;

private:
    mutable std::mutex mutex_;
    std::vector<Notification> sent_;
};

/// Quotes from a fixed table.
class ExchangeRates final : public application::ExchangeRates {
public:
    std::optional<domain::Rate> rate(std::string_view from, std::string_view to) const override;
};

/// The system clock, or a fixed one.
class Clock final : public application::Clock {
public:
    explicit Clock(const Options& options) : fixed_now_(options.fixed_now) {}

    domain::Moment now() const override;

private:
    std::optional<domain::Moment> fixed_now_;
};

}  // namespace bank::infrastructure
