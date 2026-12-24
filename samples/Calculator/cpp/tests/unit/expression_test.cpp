#include <gmock/gmock.h>

#include <numbers>
#include <string>
#include <string_view>

#include "calculator/error.hpp"
#include "calculator/parser.hpp"
#include "calculator/tokenizer.hpp"

namespace calculator {
namespace {

using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

/// Sends an expression through the tokenizer and the parser, without a session around them.
double work_out(std::string_view expression) {
    const Variables variables{{"pi", std::numbers::pi}, {"e", std::numbers::e}};
    return Parser(tokenize(expression), variables).evaluate();
}

struct ExpressionCase {
    std::string expression;
    double expected;
};

class ExpressionTest : public TestWithParam<ExpressionCase> {};

TEST_P(ExpressionTest, IsEvaluated) {
    const auto& [expression, expected] = GetParam();
    EXPECT_NEAR(work_out(expression), expected, 1e-12) << expression;
}

INSTANTIATE_TEST_SUITE_P(Operators, ExpressionTest,
                         Values(ExpressionCase{"1 + 2", 3},
                                ExpressionCase{"7 - 2 - 1", 4},
                                ExpressionCase{"2 + 3 * 4", 14},
                                ExpressionCase{"(2 + 3) * 4", 20},
                                ExpressionCase{"12 / 4 / 3", 1},
                                ExpressionCase{"7 % 4", 3},
                                ExpressionCase{"-7 % 4", 1},
                                ExpressionCase{"-3 + 5", 2},
                                ExpressionCase{"+3", 3},
                                ExpressionCase{"--3", 3},
                                ExpressionCase{"2 ^ 3 ^ 2", 512},
                                ExpressionCase{"-2 ^ 2", -4},
                                ExpressionCase{"2 ^ -1", 0.5},
                                ExpressionCase{"3! + 1", 7},
                                ExpressionCase{"3!!", 720},
                                ExpressionCase{"2 * pi", 6.283185307179586}));

INSTANTIATE_TEST_SUITE_P(Functions, ExpressionTest,
                         Values(ExpressionCase{"sqrt(16)", 4},
                                ExpressionCase{"abs(-3)", 3},
                                ExpressionCase{"sin(0)", 0},
                                ExpressionCase{"cos(0)", 1},
                                ExpressionCase{"tan(0)", 0},
                                ExpressionCase{"sin(1)", 0.8414709848078965},
                                ExpressionCase{"tan(1)", 1.5574077246549023},
                                ExpressionCase{"ln(e)", 1},
                                ExpressionCase{"log(1000)", 3},
                                ExpressionCase{"log(8, 2)", 3},
                                ExpressionCase{"round(2.5)", 3},
                                ExpressionCase{"round(2.345, 1)", 2.3},
                                ExpressionCase{"gcd(12, 18)", 6},
                                ExpressionCase{"lcm(4, 6)", 12},
                                ExpressionCase{"sum()", 0},
                                ExpressionCase{"sum(1, 2, 3)", 6},
                                ExpressionCase{"mean(1, 2, 6)", 3},
                                ExpressionCase{"median(5, 1, 3)", 3},
                                ExpressionCase{"stdev(2, 4, 4, 4, 5, 5, 7, 9)", 2},
                                ExpressionCase{"min(3, 1, 2)", 1},
                                ExpressionCase{"max(1, 3, 2)", 3}));

struct MistakeCase {
    std::string expression;
    std::string message;
};

class MistakeTest : public TestWithParam<MistakeCase> {};

TEST_P(MistakeTest, IsExplained) {
    const auto& [expression, message] = GetParam();
    EXPECT_THAT([&] { work_out(expression); }, ThrowsMessage<Error>(message)) << expression;
}

INSTANTIATE_TEST_SUITE_P(Expression, MistakeTest,
                         Values(MistakeCase{"", "the expression is not complete"},
                                MistakeCase{"1 +", "the expression is not complete"},
                                MistakeCase{"1 2", "unexpected '2' at 2"},
                                MistakeCase{"* 2", "unexpected '*' at 0"},
                                MistakeCase{"(1 + 2", "expected ')' at 6"},
                                MistakeCase{"sum(1, 2", "expected ')' at 8"},
                                MistakeCase{"nope", "unknown name 'nope'"},
                                MistakeCase{"nope(1)", "unknown function 'nope'"},
                                MistakeCase{"sqrt(1, 2)", "wrong number of arguments for 'sqrt'"},
                                MistakeCase{"sqrt()", "wrong number of arguments for 'sqrt'"},
                                MistakeCase{"log(1, 2, 3)", "wrong number of arguments for 'log'"},
                                MistakeCase{"gcd(1)", "wrong number of arguments for 'gcd'"},
                                MistakeCase{"1 / 0", "cannot divide by zero"},
                                MistakeCase{"1 % 0", "cannot divide by zero"}));

}  // namespace
}  // namespace calculator
