#include "calculator/arithmetic.hpp"

#include <gmock/gmock.h>

#include <cmath>
#include <cstdint>
#include <utility>

#include "calculator/error.hpp"

namespace calculator {
namespace {

using ::testing::TestWithParam;
using ::testing::ThrowsMessage;
using ::testing::Values;

constexpr double precision = 1e-12;

TEST(ArithmeticTest, Divides) {
    EXPECT_EQ(divide(5, 2), 2.5);
    EXPECT_THAT([] { divide(5, 0); }, ThrowsMessage<Error>("cannot divide by zero"));
}

TEST(ArithmeticTest, TheRemainderHasTheSignOfTheDivisor) {
    EXPECT_EQ(modulo(7, 3), 1);
    EXPECT_EQ(modulo(7, -3), -2);
    EXPECT_THROW(modulo(7, 0), Error);
}

TEST(ArithmeticTest, RaisesToAPower) {
    EXPECT_EQ(power(2, 10), 1024);
    EXPECT_EQ(power(0, 2), 0);
    EXPECT_EQ(power(0, 0), 1);
    EXPECT_THAT([] { power(0, -1); }, ThrowsMessage<Error>("cannot divide by zero"));
    EXPECT_THAT([] { power(-8, 0.5); }, ThrowsMessage<Error>("the power is not a real number"));
}

TEST(ArithmeticTest, TakesRoots) {
    EXPECT_EQ(square_root(9), 3);
    EXPECT_EQ(square_root(0), 0);
    EXPECT_THROW(square_root(-1), Error);
}

TEST(ArithmeticTest, TakesLogarithms) {
    EXPECT_NEAR(logarithm(32, 2), 5, precision);
    EXPECT_NEAR(logarithm(2, 0.5), -1, precision);
}

class UndefinedLogarithmTest : public TestWithParam<std::pair<double, double>> {};

TEST_P(UndefinedLogarithmTest, IsRefused) {
    const auto [value, base] = GetParam();
    EXPECT_THROW(logarithm(value, base), Error);
}

INSTANTIATE_TEST_SUITE_P(Arithmetic, UndefinedLogarithmTest,
                         Values(std::pair{0, 10}, std::pair{-1, 10}, std::pair{5, 0}, std::pair{5, -2}, std::pair{5, 1}));

class FactorialTest : public TestWithParam<std::pair<double, double>> {};

TEST_P(FactorialTest, MultipliesUp) {
    const auto [value, expected] = GetParam();
    EXPECT_EQ(factorial(value), expected);
}

INSTANTIATE_TEST_SUITE_P(Arithmetic, FactorialTest,
                         Values(std::pair{0, 1}, std::pair{1, 1}, std::pair{5, 120}, std::pair{10, 3628800}));

TEST(ArithmeticTest, TheFactorialNeedsAWholeNumberInRange) {
    EXPECT_TRUE(std::isfinite(factorial(170)));
    for (const double value : {171.0, -1.0, 2.5}) {
        EXPECT_THROW(factorial(value), Error) << value;
    }
}

struct WholeNumbersCase {
    std::int64_t left;
    std::int64_t right;
    std::int64_t expected;
};

class GreatestCommonDivisorTest : public TestWithParam<WholeNumbersCase> {};

TEST_P(GreatestCommonDivisorTest, IsFound) {
    const auto& [left, right, expected] = GetParam();
    EXPECT_EQ(greatest_common_divisor(left, right), expected);
}

INSTANTIATE_TEST_SUITE_P(Arithmetic, GreatestCommonDivisorTest,
                         Values(WholeNumbersCase{12, 18, 6}, WholeNumbersCase{-12, 18, 6}, WholeNumbersCase{17, 5, 1},
                                WholeNumbersCase{0, 4, 4}, WholeNumbersCase{4, 0, 4}));

class LeastCommonMultipleTest : public TestWithParam<WholeNumbersCase> {};

TEST_P(LeastCommonMultipleTest, IsFound) {
    const auto& [left, right, expected] = GetParam();
    EXPECT_EQ(least_common_multiple(left, right), expected);
}

INSTANTIATE_TEST_SUITE_P(Arithmetic, LeastCommonMultipleTest,
                         Values(WholeNumbersCase{4, 6, 12}, WholeNumbersCase{-4, 6, 12}, WholeNumbersCase{0, 6, 0},
                                WholeNumbersCase{6, 0, 0}));

struct RoundingCase {
    double value;
    int digits;
    double expected;
};

class RoundingTest : public TestWithParam<RoundingCase> {};

TEST_P(RoundingTest, RoundsHalfAwayFromZero) {
    const auto& [value, digits, expected] = GetParam();
    EXPECT_NEAR(round(value, digits), expected, precision);
}

INSTANTIATE_TEST_SUITE_P(Arithmetic, RoundingTest,
                         Values(RoundingCase{2.5, 0, 3}, RoundingCase{-2.5, 0, -3}, RoundingCase{2.4, 0, 2},
                                RoundingCase{1.25, 1, 1.3}, RoundingCase{1234.5678, 2, 1234.57}, RoundingCase{0, 3, 0}));

TEST(ArithmeticTest, RoundsTo0To15Digits) {
    EXPECT_EQ(round(1, 15), 1);
    EXPECT_THROW(round(1, -1), Error);
    EXPECT_THROW(round(1, 16), Error);
}

class PrimeTest : public TestWithParam<std::pair<std::int64_t, bool>> {};

TEST_P(PrimeTest, IsKnown) {
    const auto [value, expected] = GetParam();
    EXPECT_EQ(is_prime(value), expected);
}

INSTANTIATE_TEST_SUITE_P(Arithmetic, PrimeTest,
                         Values(std::pair{-3, false}, std::pair{1, false}, std::pair{2, true}, std::pair{3, true},
                                std::pair{4, false}, std::pair{9, false}, std::pair{97, true}));

}  // namespace
}  // namespace calculator
