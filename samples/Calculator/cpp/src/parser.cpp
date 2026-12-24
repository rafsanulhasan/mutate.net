#include "calculator/parser.hpp"

#include <format>
#include <utility>

#include "calculator/arithmetic.hpp"
#include "calculator/error.hpp"
#include "calculator/functions.hpp"

namespace calculator {

Parser::Parser(std::vector<Token> tokens, const Variables& variables)
    : tokens_(std::move(tokens)), variables_(variables) {}

double Parser::evaluate() {
    const double value = sum();
    if (current().kind != TokenKind::end) {
        throw Error(std::format("unexpected '{}' at {}", current().text, current().position));
    }

    return value;
}

double Parser::sum() {
    double value = product();
    while (true) {
        if (accept("+")) {
            value += product();
        } else if (accept("-")) {
            value -= product();
        } else {
            return value;
        }
    }
}

double Parser::product() {
    double value = signed_value();
    while (true) {
        if (accept("*")) {
            value *= signed_value();
        } else if (accept("/")) {
            value = divide(value, signed_value());
        } else if (accept("%")) {
            value = modulo(value, signed_value());
        } else {
            return value;
        }
    }
}

double Parser::signed_value() {
    if (accept("-")) {
        return -signed_value();
    }

    if (accept("+")) {
        return signed_value();
    }

    return power();
}

double Parser::power() {
    const double value = postfix();
    return accept("^") ? calculator::power(value, signed_value()) : value;
}

double Parser::postfix() {
    double value = primary();
    while (accept("!")) {
        value = factorial(value);
    }

    return value;
}

double Parser::primary() {
    const Token token = current();
    if (token.kind == TokenKind::number) {
        next_++;
        return token.value;
    }

    if (token.kind == TokenKind::name) {
        next_++;
        return accept("(") ? call(token.text, arguments()) : variable(token.text);
    }

    if (accept("(")) {
        const double value = sum();
        expect(")");
        return value;
    }

    if (token.kind == TokenKind::end) {
        throw Error("the expression is not complete");
    }

    throw Error(std::format("unexpected '{}' at {}", token.text, token.position));
}

std::vector<double> Parser::arguments() {
    std::vector<double> values;
    if (accept(")")) {
        return values;
    }

    do {
        values.push_back(sum());
    } while (accept(","));

    expect(")");
    return values;
}

double Parser::variable(std::string_view name) const {
    const auto found = variables_.find(name);
    if (found == variables_.end()) {
        throw Error(std::format("unknown name '{}'", name));
    }

    return found->second;
}

bool Parser::accept(std::string_view symbol) {
    if (current().kind == TokenKind::symbol && current().text == symbol) {
        next_++;
        return true;
    }

    return false;
}

void Parser::expect(std::string_view symbol) {
    if (!accept(symbol)) {
        throw Error(std::format("expected '{}' at {}", symbol, current().position));
    }
}

}  // namespace calculator
