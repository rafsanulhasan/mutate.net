#include "calculator/tokenizer.hpp"

#include <gmock/gmock.h>

#include <cstddef>
#include <string>
#include <vector>

#include "calculator/error.hpp"

namespace calculator {
namespace {

using ::testing::ElementsAre;
using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

std::vector<std::string> texts(const std::vector<Token>& tokens) {
    std::vector<std::string> result;
    for (const Token& token : tokens) {
        result.push_back(token.text);
    }

    return result;
}

struct NumberTextCase {
    std::string text;
    double value;
};

class NumberTextTest : public TestWithParam<NumberTextCase> {};

TEST_P(NumberTextTest, IsRead) {
    const auto& [text, value] = GetParam();
    EXPECT_THAT(tokenize(text), ElementsAre(Token{TokenKind::number, text, value, 0}, Token{TokenKind::end, "", 0, text.size()}));
}

INSTANTIATE_TEST_SUITE_P(Tokenizer, NumberTextTest,
                         Values(NumberTextCase{"7", 7}, NumberTextCase{"12.5", 12.5}, NumberTextCase{".5", 0.5},
                                NumberTextCase{"2e3", 2000}, NumberTextCase{"25e-1", 2.5}, NumberTextCase{"1e+2", 100},
                                NumberTextCase{"90", 90}));

TEST(TokenizerTest, SplitsNamesNumbersAndSymbols) {
    const std::vector<Token> tokens = tokenize("x_1 +\t2*Zz(a9)");
    EXPECT_THAT(texts(tokens), ElementsAre("x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""));

    std::vector<std::size_t> positions;
    for (const Token& token : tokens) {
        positions.push_back(token.position);
    }

    EXPECT_THAT(positions, ElementsAre(0, 4, 6, 7, 8, 10, 11, 13, 14));
    EXPECT_EQ(tokens[0].kind, TokenKind::name);
    EXPECT_EQ(tokens[1].kind, TokenKind::symbol);
}

TEST(TokenizerTest, AnEWithoutDigitsIsAName) {
    EXPECT_THAT(texts(tokenize("2e")), ElementsAre("2", "e", ""));
    EXPECT_THAT(texts(tokenize("2e+")), ElementsAre("2", "e", "+", ""));
}

struct UnknownTextCase {
    std::string text;
    std::string message;
};

class UnknownTextTest : public TestWithParam<UnknownTextCase> {};

TEST_P(UnknownTextTest, IsRejected) {
    const auto& [text, message] = GetParam();
    EXPECT_THAT([&] { tokenize(text); }, ThrowsMessage<Error>(message));
}

// The last one is a pound sign in UTF-8, which is two bytes.
INSTANTIATE_TEST_SUITE_P(Tokenizer, UnknownTextTest,
                         Values(UnknownTextCase{"1.2.3", "'1.2.3' is not a number"},
                                UnknownTextCase{".", "'.' is not a number"},
                                UnknownTextCase{"1 # 2", "unexpected '#' at 2"},
                                UnknownTextCase{"1 \xC2\xA3 2", "unexpected '\xC2\xA3' at 2"}));

}  // namespace
}  // namespace calculator
