#pragma once

#include <chrono>
#include <optional>
#include <vector>

#include "bank/application/ports.hpp"

namespace bank::application::month_end {

/// The outcome of month-end processing, by product.
struct Report {
    domain::Date month_end;
    std::vector<MonthEndResult> products;
    std::chrono::milliseconds duration{};

    domain::Amount total_credited() const;
    domain::Amount total_charged() const;

    /// The number of contracts processed.
    int contracts() const;

    /// The product with the largest net amount, whatever its sign; nothing without products.
    std::optional<MonthEndResult> largest() const;
};

/// The last day of a month.
domain::Date last_day_of(int year, unsigned month);

/// Runs month-end processing over every product, one after the other.
class Processor {
public:
    Processor(std::vector<MonthEndParticipant*> participants, const Clock& clock);

    /// Processes every product, in the order of the product codes. Throws std::invalid_argument unless the day is the
    /// last of its month.
    Report run(domain::Date month_end);

private:
    std::vector<MonthEndParticipant*> participants_;
    const Clock& clock_;
};

}  // namespace bank::application::month_end
