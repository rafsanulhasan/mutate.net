#include "bank/domain/currencies.hpp"

#include <functional>
#include <map>

namespace bank::domain {
namespace {

constexpr int default_places = 2;

/// The currencies the bank holds accounts in, with their decimal places.
const std::map<std::string, int, std::less<>> currency_places{
    {"EUR", 2}, {"USD", 2}, {"GBP", 2}, {"CHF", 2}, {"JPY", 0}, {"SEK", 2},
};

}  // namespace

bool is_supported_currency(std::string_view code) {
    return currency_places.contains(code);
}

int decimal_places(std::string_view code) {
    const auto found = currency_places.find(code);
    return found != currency_places.end() ? found->second : default_places;
}

std::vector<std::string> currencies() {
    std::vector<std::string> codes;
    for (const auto& [code, places] : currency_places) {
        codes.push_back(code);
    }

    return codes;
}

Amount round_to_currency(std::int64_t cents, std::int64_t divisor, std::string_view currency) {
    const std::int64_t unit = power_of_ten(2 - decimal_places(currency));
    return {div_round(cents, divisor * unit) * unit};
}

}  // namespace bank::domain
