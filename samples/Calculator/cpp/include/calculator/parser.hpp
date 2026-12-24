#pragma once

#include <cstddef>
#include <functional>
#include <map>
#include <string>
#include <string_view>
#include <vector>

#include "calculator/tokenizer.hpp"

namespace calculator {

using Variables = std::map<std::string, double, std::less<>>;

/// Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
/// then ^ (right to left), then !.
class Parser {
public:
    /// The tokens end with an end token; the variables must outlive the parser.
    Parser(std::vector<Token> tokens, const Variables& variables);

    /// Works out the whole expression.
    double evaluate();

private:
    const Token& current() const { return tokens_[next_]; }

    double sum();
    double product();
    double signed_value();
    double power();
    double postfix();
    double primary();
    std::vector<double> arguments();
    double variable(std::string_view name) const;
    bool accept(std::string_view symbol);
    void expect(std::string_view symbol);

    std::vector<Token> tokens_;
    const Variables& variables_;
    std::size_t next_ = 0;
};

}  // namespace calculator
