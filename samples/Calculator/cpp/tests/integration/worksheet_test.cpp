#include <gmock/gmock.h>

#include <cstdint>
#include <initializer_list>
#include <string>
#include <string_view>
#include <vector>

#include "calculator/error.hpp"
#include "calculator/number_bases.hpp"
#include "calculator/session.hpp"

// Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
// parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.

namespace calculator {
namespace {

using ::testing::ElementsAre;
using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

std::vector<double> type(Session& session, std::initializer_list<std::string_view> lines) {
    std::vector<double> results;
    for (const std::string_view line : lines) {
        results.push_back(session.evaluate(line));
    }

    return results;
}

TEST(WorksheetTest, ARightTriangle) {
    Session session;
    EXPECT_THAT(type(session, {"a = 3", "b = 4", "c = sqrt(a ^ 2 + b ^ 2)", "round(sin(1) ^ 2 + cos(1) ^ 2, 12)", "cos(1)", "c * +-2"}),
                ElementsAre(3, 4, 5, 1, 0.5403023058681398, -10));
}

TEST(WorksheetTest, ALoanOf1000Over3Years) {
    Session session;
    type(session, {"rate = 0.069 / 12", "growth = (1 + rate) ^ 36", "payment = round(1000 * rate * growth / (growth - 1), 2)"});
    EXPECT_EQ(session.answer(), 30.83);
    session.memory_add();
    EXPECT_EQ(session.evaluate("round(payment * 36 - 1000, 2)"), 109.88);
    EXPECT_EQ(session.memory_recall(), 30.83);
    EXPECT_EQ(session.history().size(), 4);
}

TEST(WorksheetTest, CirclesAndGrowthUseTheConstants) {
    Session session;
    EXPECT_THAT(type(session, {"A = 2", "round(pi * A ^ 2, 2)", "round(e ^ A, 2)"}), ElementsAre(2, 12.57, 7.39));
}

TEST(WorksheetTest, NumbersInOtherBases) {
    Session session;
    const auto answer = static_cast<std::int64_t>(session.evaluate("2 ^ 8 - 1"));
    EXPECT_EQ(format_base(answer, 2), "11111111");
    EXPECT_EQ(format_base(answer, 16), "FF");
    EXPECT_EQ(static_cast<double>(parse_base("ff", 16)), session.answer());
}

TEST(WorksheetTest, WholeNumbers) {
    Session session;
    EXPECT_THAT(type(session, {"lcm(0, 0)", "lcm(0, 5)", "lcm(5, 0)", "gcd(0, 7)", "lcm(-4, 6)", "5!"}),
                ElementsAre(0, 0, 0, 7, 12, 120));
}

struct WrongLineCase {
    std::string line;
    std::string message;
};

class WrongLineTest : public TestWithParam<WrongLineCase> {};

TEST_P(WrongLineTest, IsExplainedAndLeavesTheWorksheetAsItWas) {
    const auto& [line, message] = GetParam();
    Session session;
    session.evaluate("x = 5");
    EXPECT_THAT([&] { session.evaluate(line); }, ThrowsMessage<Error>(message));
    EXPECT_THROW(session.evaluate("x = " + line), Error);

    EXPECT_EQ(session.answer(), 5);
    EXPECT_EQ(session.evaluate("x"), 5);
    EXPECT_THAT(session.history(), ElementsAre(HistoryEntry{"x = 5", 5}, HistoryEntry{"x", 5}));
}

INSTANTIATE_TEST_SUITE_P(Worksheet, WrongLineTest,
                         Values(WrongLineCase{"sqrt(-1)", "the root of a negative number is not real"},
                                WrongLineCase{"ln(0)", "the logarithm is not defined"},
                                WrongLineCase{"log(2, 1)", "the logarithm is not defined"},
                                WrongLineCase{"(-1)!", "the factorial needs a whole number from 0 to 170"},
                                WrongLineCase{"171!", "the factorial needs a whole number from 0 to 170"},
                                WrongLineCase{"2.5!", "the factorial needs a whole number from 0 to 170"},
                                WrongLineCase{"(-8) ^ 0.5", "the power is not a real number"},
                                WrongLineCase{"round(1, 16)", "round to 0 to 15 digits"},
                                WrongLineCase{"round(1, -1)", "round to 0 to 15 digits"},
                                WrongLineCase{"round(1, 2, 3)", "wrong number of arguments for 'round'"},
                                WrongLineCase{"round()", "wrong number of arguments for 'round'"},
                                WrongLineCase{"log()", "wrong number of arguments for 'log'"},
                                WrongLineCase{"lcm(1)", "wrong number of arguments for 'lcm'"},
                                WrongLineCase{"lcm(1, 2, 3)", "wrong number of arguments for 'lcm'"},
                                WrongLineCase{"gcd(1, 2, 3)", "wrong number of arguments for 'gcd'"},
                                WrongLineCase{"mean()", "at least one value is needed"},
                                WrongLineCase{"min()", "at least one value is needed"},
                                WrongLineCase{"max()", "at least one value is needed"},
                                WrongLineCase{"median()", "at least one value is needed"},
                                WrongLineCase{"stdev()", "at least one value is needed"},
                                WrongLineCase{"1.2.3", "'1.2.3' is not a number"},
                                WrongLineCase{"2 $ 3", "unexpected '$' at 2"}));

}  // namespace
}  // namespace calculator
