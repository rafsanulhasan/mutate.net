#include "bank/application/month_end/processor.hpp"

#include <algorithm>
#include <format>
#include <stdexcept>
#include <utility>

namespace bank::application::month_end {

using domain::Amount;
using domain::Date;

Amount Report::total_credited() const {
    Amount total;
    for (const MonthEndResult& product : products) {
        total += product.credited;
    }

    return total;
}

Amount Report::total_charged() const {
    Amount total;
    for (const MonthEndResult& product : products) {
        total += product.charged;
    }

    return total;
}

int Report::contracts() const {
    int total = 0;
    for (const MonthEndResult& product : products) {
        total += product.contracts;
    }

    return total;
}

std::optional<MonthEndResult> Report::largest() const {
    if (products.empty()) {
        return std::nullopt;
    }

    return *std::ranges::max_element(products, {}, [](const MonthEndResult& product) { return product.net().abs(); });
}

Date last_day_of(int year, unsigned month) {
    return domain::add_months(domain::make_date(year, month, 1), 1) - std::chrono::days{1};
}

Processor::Processor(std::vector<MonthEndParticipant*> participants, const Clock& clock)
    : participants_(std::move(participants)), clock_(clock) {}

Report Processor::run(Date month_end) {
    if (domain::day_of(month_end + std::chrono::days{1}) != 1) {
        throw std::invalid_argument(
            std::format("{}: month-end processing runs on the last day of a month", domain::to_string(month_end)));
    }

    const domain::Moment started = clock_.now();
    auto ordered = participants_;
    std::ranges::stable_sort(ordered, {}, &MonthEndParticipant::product);

    std::vector<MonthEndResult> results;
    for (MonthEndParticipant* participant : ordered) {
        results.push_back(participant->apply_month_end(month_end));
    }

    return {month_end, results, clock_.now() - started};
}

}  // namespace bank::application::month_end
