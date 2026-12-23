namespace Calculator.UnitTests;

public sealed class StatisticsTests
{
    [Fact]
    public void Sums_and_averages()
    {
        Assert.Equal(10, Statistics.Sum([1, 2, 3, 4]));
        Assert.Equal(0, Statistics.Sum([]));
        Assert.Equal(2.5, Statistics.Mean([1, 2, 3, 4]));
    }

    [Fact]
    public void The_median_is_the_middle_or_the_mean_of_the_two_middle_values()
    {
        Assert.Equal(3, Statistics.Median([5, 3, 1]));
        Assert.Equal(4, Statistics.Median([9, 1, 3, 5]));
    }

    [Fact]
    public void Measures_spread()
    {
        Assert.Equal(4, Statistics.Variance([2, 4, 4, 4, 5, 5, 7, 9]));
        Assert.Equal(2, Statistics.StandardDeviation([2, 4, 4, 4, 5, 5, 7, 9]));
    }

    [Fact]
    public void Finds_the_ends()
    {
        Assert.Equal(-1, Statistics.Smallest([2, -1, 4]));
        Assert.Equal(4, Statistics.Largest([2, 4, -1]));
    }

    [Fact]
    public void Needs_values()
    {
        Assert.Throws<CalculatorException>(() => Statistics.Mean([]));
        Assert.Throws<CalculatorException>(() => Statistics.Median([]));
        Assert.Throws<CalculatorException>(() => Statistics.Variance([]));
        Assert.Throws<CalculatorException>(() => Statistics.Smallest([]));
        Assert.Throws<CalculatorException>(() => Statistics.Largest([]));
    }
}
