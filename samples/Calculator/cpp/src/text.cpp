#include "calculator/text.hpp"

namespace calculator {
namespace {

/// Whether a byte belongs to the character before it.
bool continues(char byte) {
    return (static_cast<unsigned char>(byte) & 0xC0) == 0x80;
}

}  // namespace

std::string_view character_at(std::string_view text, std::size_t position) {
    std::size_t end = position + 1;
    while (end < text.size() && continues(text[end])) {
        end++;
    }

    return text.substr(position, end - position);
}

}  // namespace calculator
