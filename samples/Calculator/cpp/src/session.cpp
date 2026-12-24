#include "calculator/session.hpp"

#include <format>
#include <numbers>
#include <utility>

#include "calculator/error.hpp"

namespace calculator {
namespace {

bool is_reserved(std::string_view name) {
    return name == "pi" || name == "e" || name == "ans";
}

std::string trim(std::string_view text) {
    constexpr std::string_view blanks = " \t";
    const std::size_t first = text.find_first_not_of(blanks);
    const std::size_t last = text.find_last_not_of(blanks);
    return std::string(text.substr(first, last - first + 1));
}

}  // namespace

Session::Session() : variables_{{"pi", std::numbers::pi}, {"e", std::numbers::e}, {"ans", 0}} {}

double Session::evaluate(std::string_view expression) {
    std::vector<Token> tokens = tokenize(expression);
    const std::string name = tokens[0].text;
    const bool assigns = tokens.size() > 2 && tokens[0].kind == TokenKind::name && tokens[1].text == "=";
    if (assigns) {
        if (is_reserved(name)) {
            throw Error(std::format("'{}' cannot be changed", name));
        }

        tokens.erase(tokens.begin(), tokens.begin() + 2);
    }

    const double result = Parser(std::move(tokens), variables_).evaluate();
    if (assigns) {
        variables_[name] = result;
    }

    variables_["ans"] = result;
    remember({trim(expression), result});
    return result;
}

double Session::memory_recall() {
    variables_["ans"] = memory_;
    return memory_;
}

void Session::remember(HistoryEntry entry) {
    history_.push_back(std::move(entry));
    if (history_.size() > history_limit) {
        history_.erase(history_.begin());
    }
}

}  // namespace calculator
