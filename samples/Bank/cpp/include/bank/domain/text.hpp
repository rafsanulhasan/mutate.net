#pragma once

#include <algorithm>
#include <cstddef>
#include <string>
#include <string_view>

namespace bank::domain {

constexpr bool is_capital(char c) {
    return c >= 'A' && c <= 'Z';
}

constexpr bool is_digit(char c) {
    return c >= '0' && c <= '9';
}

/// The text with its letters a to z as capitals.
std::string to_upper(std::string_view text);

/// The text with its letters A to Z as small ones.
std::string to_lower(std::string_view text);

/// The text without the blanks around it.
std::string trim(std::string_view text);

/// The number of characters in UTF-8 text.
constexpr std::size_t length(std::string_view text) {
    return static_cast<std::size_t>(
        std::ranges::count_if(text, [](char c) { return (static_cast<unsigned char>(c) & 0xC0) != 0x80; }));
}

}  // namespace bank::domain
