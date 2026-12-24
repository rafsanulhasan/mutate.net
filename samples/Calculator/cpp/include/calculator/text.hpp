#pragma once

#include <cstddef>
#include <string_view>

namespace calculator {

/// The whole UTF-8 character that starts at a position, to show it in a message.
std::string_view character_at(std::string_view text, std::size_t position);

}  // namespace calculator
