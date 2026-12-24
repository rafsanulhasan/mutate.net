#include "bank/domain/amount.hpp"

#include <cstddef>
#include <format>

namespace bank::domain {

std::string format_fixed(std::int64_t value, int places) {
    std::string_view sign = "";
    if (value < 0) {
        sign = "-";
        value = -value;
    }

    if (places == 0) {
        return std::format("{}{}", sign, value);
    }

    const std::int64_t unit = power_of_ten(places);
    return std::format("{}{}.{:0{}}", sign, value / unit, value % unit, places);
}

std::string group_thousands(std::string_view number) {
    std::string text(number);
    const std::size_t first = text.starts_with('-') ? 1 : 0;
    const std::size_t point = text.find('.');
    std::size_t position = point == std::string::npos ? text.size() : point;
    while (position > first + 3) {
        position -= 3;
        text.insert(position, ",");
    }

    return text;
}

std::string to_string(Amount amount) {
    return format_fixed(amount.units, 2);
}

std::string to_grouped(Amount amount) {
    return group_thousands(to_string(amount));
}

std::string to_percent(Rate rate) {
    return format_fixed(div_round_away(rate.units, rate_scale / 100'00), 2) + " %";
}

}  // namespace bank::domain
