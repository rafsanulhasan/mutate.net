#include "calculator/number_bases.hpp"

#include <algorithm>
#include <cstddef>
#include <format>

#include "calculator/error.hpp"
#include "calculator/text.hpp"

namespace calculator {
namespace {

constexpr std::string_view digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

void require_base(int base) {
    if (base < 2 || base > 36) {
        throw Error("the base must be 2 to 36");
    }
}

char to_upper(char c) {
    return c >= 'a' && c <= 'z' ? static_cast<char>(c - 'a' + 'A') : c;
}

}  // namespace

std::string format_base(std::int64_t value, int base) {
    require_base(base);
    if (value == 0) {
        return "0";
    }

    // Unsigned, because the lowest number has no positive counterpart.
    std::uint64_t rest = static_cast<std::uint64_t>(value);
    if (value < 0) {
        rest = 0 - rest;
    }

    const std::uint64_t divisor = static_cast<std::uint64_t>(base);
    std::string text;
    for (; rest > 0; rest /= divisor) {
        text += digits[rest % divisor];
    }

    if (value < 0) {
        text += '-';
    }

    std::ranges::reverse(text);
    return text;
}

std::int64_t parse_base(std::string_view text, int base) {
    require_base(base);
    const bool negative = text.starts_with('-');
    if (negative) {
        text.remove_prefix(1);
    }

    if (text.empty()) {
        throw Error("a number needs digits");
    }

    std::int64_t value = 0;
    for (std::size_t i = 0; i < text.size(); i++) {
        const std::size_t digit = digits.find(to_upper(text[i]));
        if (digit == std::string_view::npos || digit >= static_cast<std::size_t>(base)) {
            throw Error(std::format("'{}' is not a digit in base {}", character_at(text, i), base));
        }

        value = value * base + static_cast<std::int64_t>(digit);
    }

    return negative ? -value : value;
}

}  // namespace calculator
