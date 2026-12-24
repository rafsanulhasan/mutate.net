#include "bank/domain/money.hpp"

#include <gtest/gtest.h>

#include <cstdint>
#include <string>

#include "bank/domain/currencies.hpp"

namespace bank::domain {
namespace {

using ::testing::TestWithParam;
using ::testing::Values;

Money eur(std::int64_t units) {
    return {Precise{units}, "EUR"};
}

struct SumCase {
    std::int64_t left;
    std::int64_t right;
    std::int64_t sum;
};

class MoneySumTest : public TestWithParam<SumCase> {};

TEST_P(MoneySumTest, IsExact) {
    const auto& [left, right, sum] = GetParam();
    EXPECT_EQ(eur(left) + eur(right), eur(sum));
}

INSTANTIATE_TEST_SUITE_P(Money, MoneySumTest,
                         Values(SumCase{10'2500, 4'7500, 15'0000}, SumCase{-3'0000, 3'0000, 0}, SumCase{1000, 2000, 3000}));

TEST(MoneyTest, CurrenciesDoNotMix) {
    const Money usd{Precise{1'0000}, "USD"};
    EXPECT_THROW(eur(1'0000) + usd, CurrencyMismatch);
    EXPECT_THROW((void)(eur(1'0000) > usd), CurrencyMismatch);
}

TEST(MoneyTest, Compares) {
    const Money one = eur(1'0000);
    const Money two = eur(2'0000);
    EXPECT_TRUE(two > one);
    EXPECT_TRUE(one < two);
    EXPECT_TRUE(one <= eur(1'0000));
    EXPECT_TRUE(two >= one);
    EXPECT_FALSE(one >= two);

    const Money difference = one - two;
    EXPECT_EQ(difference, eur(-1'0000));
    EXPECT_TRUE(difference.is_negative());
    EXPECT_EQ(difference.abs(), one);
}

struct RoundingCase {
    std::int64_t amount;
    std::string currency;
    std::int64_t expected;
};

class MoneyRoundingTest : public TestWithParam<RoundingCase> {};

TEST_P(MoneyRoundingTest, FollowsTheCurrency) {
    const auto& [amount, currency, expected] = GetParam();
    EXPECT_EQ((Money{Precise{amount}, currency}.round().amount), Precise{expected});
}

INSTANTIATE_TEST_SUITE_P(Money, MoneyRoundingTest,
                         Values(RoundingCase{2'3450, "EUR", 2'3400}, RoundingCase{2'3550, "EUR", 2'3600},
                                RoundingCase{123'5000, "JPY", 124'0000}));

TEST(MoneyTest, IsWrittenWithItsCurrency) {
    EXPECT_EQ(eur(1234'5000).to_string(), "1,234.50 EUR");
}

TEST(CurrenciesTest, AreInATable) {
    EXPECT_TRUE(is_supported_currency("CHF"));
    EXPECT_FALSE(is_supported_currency("XYZ"));
    EXPECT_EQ(decimal_places("JPY"), 0);
    EXPECT_EQ(decimal_places("XYZ"), 2);
    EXPECT_EQ(currencies().size(), 6);
}

}  // namespace
}  // namespace bank::domain
