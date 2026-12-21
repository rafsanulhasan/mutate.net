using Calculator;

namespace Calculator.Tests;

public class CalcTests
{
    [Fact]
    public void Add_adds() => Assert.Equal(5, Calc.Add(2, 3));

    [Fact]
    public void Divide_divides() => Assert.Equal(2, Calc.Divide(6, 3));

    [Fact]
    public void Divide_by_zero_throws() => Assert.Throws<DivideByZeroException>(() => Calc.Divide(1, 0));

    [Fact]
    public void Clamp_keeps_values_in_range() => Assert.Equal(5, Calc.Clamp(5, 0, 10));

    [Fact]
    public void Describe_zero() => Assert.Equal("zero", Calc.Describe(0));

    [Fact]
    [Trait("Category", "Slow")]
    public void Power_multiplies() => Assert.Equal(1024, Calc.Power(2, 10));
}

public class DefaultsTests
{
    [Fact]
    public void Limit_is_one_hundred() => Assert.Equal(100, Defaults.Limit);
}
