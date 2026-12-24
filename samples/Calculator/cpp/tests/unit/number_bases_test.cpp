#include "calculator/number_bases.hpp"

#include <gmock/gmock.h>

#include <cstdint>
#include <string>

#include "calculator/error.hpp"

namespace calculator {
namespace {

using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

struct NumberCase {
    std::int64_t value;
    int base;
    std::string text;
};

class NumberBaseTest : public TestWithParam<NumberCase> {};

TEST_P(NumberBaseTest, FormatsAndParses) {
    const auto& [value, base, text] = GetParam();
    EXPECT_EQ(format_base(value, base), text);
    EXPECT_EQ(parse_base(text, base), value);
}

INSTANTIATE_TEST_SUITE_P(NumberBases, NumberBaseTest,
                         Values(NumberCase{10, 2, "1010"}, NumberCase{255, 16, "FF"}, NumberCase{-255, 16, "-FF"},
                                NumberCase{35, 36, "Z"}, NumberCase{0, 2, "0"}));

TEST(NumberBasesTest, ParsesLowerCase) {
    EXPECT_EQ(parse_base("ff", 16), 255);
}

struct OtherTextCase {
    std::string text;
    int base;
    std::string message;
};

class OtherTextTest : public TestWithParam<OtherTextCase> {};

TEST_P(OtherTextTest, IsRejected) {
    const auto& [text, base, message] = GetParam();
    EXPECT_THAT([&] { parse_base(text, base); }, ThrowsMessage<Error>(message));
}

INSTANTIATE_TEST_SUITE_P(NumberBases, OtherTextTest,
                         Values(OtherTextCase{"", 10, "a number needs digits"},
                                OtherTextCase{"-", 10, "a number needs digits"},
                                OtherTextCase{"12", 2, "'2' is not a digit in base 2"},
                                OtherTextCase{"1?", 10, "'?' is not a digit in base 10"},
                                OtherTextCase{"1", 1, "the base must be 2 to 36"},
                                OtherTextCase{"1", 37, "the base must be 2 to 36"}));

TEST(NumberBasesTest, FormatsInBase2To36Only) {
    EXPECT_THROW(format_base(1, 1), Error);
    EXPECT_THROW(format_base(1, 37), Error);
}

}  // namespace
}  // namespace calculator
