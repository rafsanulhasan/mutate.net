#pragma once

#include <cstdint>
#include <string>
#include <string_view>

namespace calculator {

/// Writes a whole number in base 2 to 36.
std::string format_base(std::int64_t value, int base);

/// Reads a whole number in base 2 to 36.
std::int64_t parse_base(std::string_view text, int base);

}  // namespace calculator
