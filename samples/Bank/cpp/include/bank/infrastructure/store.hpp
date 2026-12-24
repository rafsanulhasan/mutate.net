#pragma once

#include <chrono>
#include <map>
#include <mutex>
#include <optional>
#include <shared_mutex>
#include <thread>
#include <vector>

#include "bank/domain/uuid.hpp"
#include "bank/infrastructure/options.hpp"

namespace bank::infrastructure {

/// An in-memory table with an optional simulated latency, safe for use by several threads.
/// It lists its items in the order they were first put.
template <class T>
class Store {
public:
    explicit Store(const Options& options) : latency_(options.latency) {}

    std::optional<T> find(const domain::Uuid& id) const {
        delay();
        const std::shared_lock lock(mutex_);
        const auto found = items_.find(id);
        if (found == items_.end()) {
            return std::nullopt;
        }

        return found->second;
    }

    void put(const domain::Uuid& id, const T& item) {
        delay();
        const std::unique_lock lock(mutex_);
        if (!items_.contains(id)) {
            order_.push_back(id);
        }

        items_.insert_or_assign(id, item);
    }

    template <class Predicate>
    std::vector<T> where(Predicate matches) const {
        delay();
        const std::shared_lock lock(mutex_);
        std::vector<T> found;
        for (const domain::Uuid& id : order_) {
            const T& item = items_.at(id);
            if (matches(item)) {
                found.push_back(item);
            }
        }

        return found;
    }

    std::vector<T> all() const {
        return where([](const T&) { return true; });
    }

private:
    void delay() const {
        if (latency_ > std::chrono::milliseconds::zero()) {
            std::this_thread::sleep_for(latency_);
        }
    }

    std::chrono::milliseconds latency_;
    mutable std::shared_mutex mutex_;
    std::map<domain::Uuid, T> items_;
    std::vector<domain::Uuid> order_;
};

}  // namespace bank::infrastructure
