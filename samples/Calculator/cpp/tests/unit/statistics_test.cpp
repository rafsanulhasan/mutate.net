#include "calculator/statistics.hpp"

#include <gtest/gtest.h>

#include <vector>

#include "calculator/error.hpp"

namespace calculator {
namespace {

TEST(StatisticsTest, SumsAndAverages) {
    EXPECT_EQ(sum({1, 2, 3, 4}), 10);
    EXPECT_EQ(sum({}), 0);
    EXPECT_EQ(mean({1, 2, 3, 4}), 2.5);
}

TEST(StatisticsTest, TheMedianIsTheMiddleOrTheMeanOfTheTwoMiddleValues) {
    EXPECT_EQ(median({5, 3, 1}), 3);
    EXPECT_EQ(median({9, 1, 3, 5}), 4);
}

TEST(StatisticsTest, MeasuresSpread) {
    const std::vector<double> values{2, 4, 4, 4, 5, 5, 7, 9};
    EXPECT_EQ(variance(values), 4);
    EXPECT_EQ(standard_deviation(values), 2);
}

TEST(StatisticsTest, FindsTheEnds) {
    EXPECT_EQ(smallest({2, -1, 4}), -1);
    EXPECT_EQ(largest({2, 4, -1}), 4);
}

TEST(StatisticsTest, NeedsValues) {
    EXPECT_THROW(mean({}), Error);
    EXPECT_THROW(median({}), Error);
    EXPECT_THROW(variance({}), Error);
    EXPECT_THROW(smallest({}), Error);
    EXPECT_THROW(largest({}), Error);
}

}  // namespace
}  // namespace calculator
