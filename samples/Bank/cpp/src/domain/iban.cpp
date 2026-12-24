#include "bank/domain/iban.hpp"

#include <algorithm>
#include <format>

#include "bank/domain/text.hpp"

namespace bank::domain {
namespace {

/// Reads letters as 10 to 35; the text holds nothing but capital letters and digits.
int mod97(std::string_view text) {
    int rest = 0;
    for (const char c : text) {
        rest = is_capital(c) ? (rest * 100 + (c - 'A' + 10)) % 97 : (rest * 10 + (c - '0')) % 97;
    }

    return rest;
}

}  // namespace

std::string make_iban(std::string_view country, std::string_view bank, std::int64_t number) {
    const std::string prefix = to_upper(country);
    const std::string bban = std::format("{}{:010}", to_upper(bank), number);
    const int check = 98 - mod97(bban + prefix + "00");
    return std::format("{}{:02}{}", prefix, check, bban);
}

bool is_valid_iban(std::string_view iban) {
    std::string compact = to_upper(iban);
    std::erase(compact, ' ');
    if (compact.size() < 15 || compact.size() > 34) {
        return false;
    }

    if (!std::ranges::all_of(compact, [](char c) { return is_capital(c) || is_digit(c); })) {
        return false;
    }

    return mod97(compact.substr(4) + compact.substr(0, 4)) == 1;
}

}  // namespace bank::domain
