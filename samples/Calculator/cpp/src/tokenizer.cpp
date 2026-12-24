#include "calculator/tokenizer.hpp"

#include <charconv>
#include <format>
#include <system_error>

#include "calculator/error.hpp"
#include "calculator/text.hpp"

namespace calculator {
namespace {

constexpr std::string_view symbols = "+-*/%^!(),=";

bool is_digit(char c) {
    return c >= '0' && c <= '9';
}

bool is_letter(char c) {
    return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
}

/// The end of digits, an optional fraction and an optional exponent ("12.5e-3").
std::size_t number_end(std::string_view text, std::size_t start) {
    std::size_t end = start;
    while (end < text.size() && (is_digit(text[end]) || text[end] == '.')) {
        end++;
    }

    if (end < text.size() && text[end] == 'e') {
        std::size_t exponent = end + 1;
        if (exponent < text.size() && (text[exponent] == '+' || text[exponent] == '-')) {
            exponent++;
        }

        if (exponent < text.size() && is_digit(text[exponent])) {
            end = exponent;
            while (end < text.size() && is_digit(text[end])) {
                end++;
            }
        }
    }

    return end;
}

double parse_number(std::string_view text) {
    double value = 0;
    const char* last = text.data() + text.size();
    const auto [stop, error] = std::from_chars(text.data(), last, value);
    if (error != std::errc{} || stop != last) {
        throw Error(std::format("'{}' is not a number", text));
    }

    return value;
}

}  // namespace

std::vector<Token> tokenize(std::string_view text) {
    std::vector<Token> tokens;
    std::size_t position = 0;
    while (position < text.size()) {
        const char c = text[position];
        if (c == ' ' || c == '\t') {
            position++;
        } else if (is_digit(c) || c == '.') {
            const std::size_t end = number_end(text, position);
            const std::string_view number = text.substr(position, end - position);
            tokens.push_back({TokenKind::number, std::string(number), parse_number(number), position});
            position = end;
        } else if (is_letter(c)) {
            std::size_t end = position + 1;
            while (end < text.size() && (is_letter(text[end]) || is_digit(text[end]))) {
                end++;
            }

            tokens.push_back({TokenKind::name, std::string(text.substr(position, end - position)), 0, position});
            position = end;
        } else if (symbols.find(c) != std::string_view::npos) {
            tokens.push_back({TokenKind::symbol, std::string(1, c), 0, position});
            position++;
        } else {
            throw Error(std::format("unexpected '{}' at {}", character_at(text, position), position));
        }
    }

    tokens.push_back({TokenKind::end, "", 0, text.size()});
    return tokens;
}

}  // namespace calculator
