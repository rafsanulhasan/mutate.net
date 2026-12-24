#pragma once

#include <array>
#include <compare>
#include <cstdint>
#include <string>

namespace bank::domain {

/// A 128-bit id. The default one is nil and stands for no id.
struct Uuid {
    std::array<std::uint8_t, 16> bytes{};

    /// A random (version 4) id.
    static Uuid random();

    /// Writes 01234567-89ab-cdef-0123-456789abcdef.
    std::string to_string() const;

    friend auto operator<=>(const Uuid&, const Uuid&) = default;
};

}  // namespace bank::domain
