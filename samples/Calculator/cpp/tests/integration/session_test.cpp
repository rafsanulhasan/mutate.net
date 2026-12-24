#include "calculator/session.hpp"

#include <gmock/gmock.h>

#include <cstddef>
#include <format>
#include <string>

#include "calculator/error.hpp"

namespace calculator {
namespace {

using ::testing::ElementsAre;
using ::testing::IsEmpty;
using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

TEST(SessionTest, KeepsTheLastAnswer) {
    Session session;
    EXPECT_EQ(session.answer(), 0);
    session.evaluate("6 * 7");
    EXPECT_EQ(session.answer(), 42);
    EXPECT_EQ(session.evaluate("ans + 1"), 43);
}

TEST(SessionTest, KeepsVariables) {
    Session session;
    EXPECT_EQ(session.evaluate("x = 2 * 3"), 6);
    EXPECT_EQ(session.evaluate("x ^ 2"), 36);
    EXPECT_EQ(session.evaluate("x = x + 1"), 7);
    EXPECT_EQ(session.evaluate("x"), 7);
}

class ConstantTest : public TestWithParam<std::string> {};

TEST_P(ConstantTest, CannotBeChanged) {
    const std::string name = GetParam();
    EXPECT_THAT([&] { Session().evaluate(name + " = 1"); }, ThrowsMessage<Error>(std::format("'{}' cannot be changed", name)));
}

INSTANTIATE_TEST_SUITE_P(Session, ConstantTest, Values("pi", "e", "ans"));

TEST(SessionTest, AnAssignmentNeedsANameAndAValue) {
    Session session;
    EXPECT_THROW(session.evaluate("1 = 2"), Error);
    EXPECT_THROW(session.evaluate("x ="), Error);
}

TEST(SessionTest, TheMemoryAddsSubtractsRecallsAndClears) {
    Session session;
    session.evaluate("5");
    session.memory_add();
    session.memory_add();
    session.evaluate("3");
    session.memory_subtract();
    EXPECT_EQ(session.memory(), 7);
    EXPECT_EQ(session.memory_recall(), 7);
    EXPECT_EQ(session.answer(), 7);
    session.memory_clear();
    EXPECT_EQ(session.memory(), 0);
}

TEST(SessionTest, KeepsAHistory) {
    Session session;
    session.evaluate(" 1 + 1 ");
    session.evaluate("y = 5");
    EXPECT_THAT(session.history(), ElementsAre(HistoryEntry{"1 + 1", 2}, HistoryEntry{"y = 5", 5}));
    session.clear_history();
    EXPECT_THAT(session.history(), IsEmpty());
}

TEST(SessionTest, TheHistoryDropsItsOldestLine) {
    Session session;
    for (std::size_t i = 1; i <= history_limit; i++) {
        session.evaluate(std::to_string(i));
    }

    ASSERT_EQ(session.history().size(), 20);
    EXPECT_EQ(session.history().front().result, 1);

    session.evaluate("21");
    ASSERT_EQ(session.history().size(), 20);
    EXPECT_EQ(session.history().front().result, 2);
    EXPECT_EQ(session.history().back().result, 21);
}

}  // namespace
}  // namespace calculator
