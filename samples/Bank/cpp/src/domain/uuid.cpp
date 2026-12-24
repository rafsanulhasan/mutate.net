#include "bank/domain/uuid.hpp"

#include <cstddef>
#include <format>
#include <random>

namespace bank::domain {

Uuid Uuid::random() {
    thread_local std::mt19937_64 generator{std::random_device{}()};
    std::uniform_int_distribution<int> any_byte(0, 255);
    Uuid id;
    for (std::uint8_t& byte : id.bytes) {
        byte = static_cast<std::uint8_t>(any_byte(generator));
    }

    // Version 4, variant 1.
    id.bytes[6] = static_cast<std::uint8_t>((id.bytes[6] & 0x0F) | 0x40);
    id.bytes[8] = static_cast<std::uint8_t>((id.bytes[8] & 0x3F) | 0x80);
    return id;
}

std::string Uuid::to_string() const {
    std::string text;
    for (std::size_t i = 0; i < bytes.size(); i++) {
        if (i == 4 || i == 6 || i == 8 || i == 10) {
            text += "-";
        }

        text += std::format("{:02x}", bytes[i]);
    }

    return text;
}

}  // namespace bank::domain
