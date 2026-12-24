#pragma once

#include <cstddef>
#include <string>
#include <string_view>
#include <vector>

namespace calculator {

enum class TokenKind { number, name, symbol, end };

/// One piece of an expression, and where it starts.
struct Token {
    TokenKind kind;
    std::string text;
    double value;
    std::size_t position;

    friend bool operator==(const Token&, const Token&) = default;
};

/// Splits an expression into numbers, names and symbols, with an end token after them.
std::vector<Token> tokenize(std::string_view text);

}  // namespace calculator
