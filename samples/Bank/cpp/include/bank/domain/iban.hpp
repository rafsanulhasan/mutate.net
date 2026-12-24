#pragma once

#include <cstdint>
#include <string>
#include <string_view>

namespace bank::domain {

/// Builds an account number in IBAN form.
std::string make_iban(std::string_view country, std::string_view bank, std::int64_t number);

/// Checks the length, the characters and the check digits; spaces are ignored.
bool is_valid_iban(std::string_view iban);

}  // namespace bank::domain
