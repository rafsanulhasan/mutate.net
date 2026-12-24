#pragma once

#include <chrono>
#include <optional>

#include "bank/domain/date.hpp"

namespace bank::infrastructure {

/// How the in-memory infrastructure behaves.
struct Options {
    /// A delay on every repository call, standing in for a database round trip.
    std::chrono::milliseconds latency{0};

    /// The fixed "now" of the clock; without one it is the system clock.
    std::optional<domain::Moment> fixed_now;
};

}  // namespace bank::infrastructure
