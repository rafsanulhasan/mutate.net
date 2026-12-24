#include "bank/domain/text.hpp"

namespace bank::domain {

std::string to_upper(std::string_view text) {
    std::string result(text);
    for (char& c : result) {
        if (c >= 'a' && c <= 'z') {
            c = static_cast<char>(c - 'a' + 'A');
        }
    }

    return result;
}

std::string to_lower(std::string_view text) {
    std::string result(text);
    for (char& c : result) {
        if (is_capital(c)) {
            c = static_cast<char>(c - 'A' + 'a');
        }
    }

    return result;
}

std::string trim(std::string_view text) {
    constexpr std::string_view blanks = " \t\r\n";
    const std::size_t first = text.find_first_not_of(blanks);
    if (first == std::string_view::npos) {
        return "";
    }

    return std::string(text.substr(first, text.find_last_not_of(blanks) - first + 1));
}

}  // namespace bank::domain
