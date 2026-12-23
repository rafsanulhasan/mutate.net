namespace Calculator.UnitTests;

public sealed class ArithmeticTests
{
    [Fact]
    public void Divides()
    {
        Assert.Equal(2.5, Arithmetic.Divide(5, 2));
        Assert.Equal("cannot divide by zero", Assert.Throws<CalculatorException>(() => Arithmetic.Divide(5, 0)).Message);
    }

    [Fact]
    public void The_remainder_has_the_sign_of_the_divisor()
    {
        Assert.Equal(1, Arithmetic.Modulo(7, 3));
        Assert.Equal(-2, Arithmetic.Modulo(7, -3));
        Assert.Throws<CalculatorException>(() => Arithmetic.Modulo(7, 0));
    }

    [Fact]
    public void Raises_to_a_power()
    {
        Assert.Equal(1024, Arithmetic.Power(2, 10));
        Assert.Equal(0, Arithmetic.Power(0, 2));
        Assert.Equal(1, Arithmetic.Power(0, 0));
        Assert.Equal("cannot divide by zero", Assert.Throws<CalculatorException>(() => Arithmetic.Power(0, -1)).Message);
        Assert.Equal("the power is not a real number", Assert.Throws<CalculatorException>(() => Arithmetic.Power(-8, 0.5)).Message);
    }

    [Fact]
    public void Takes_roots()
    {
        Assert.Equal(3, Arithmetic.SquareRoot(9));
        Assert.Equal(0, Arithmetic.SquareRoot(0));
        Assert.Throws<CalculatorException>(() => Arithmetic.SquareRoot(-1));
    }

    [Fact]
    public void Takes_logarithms()
    {
        Assert.Equal(5, Arithmetic.Logarithm(32, 2), 12);
        Assert.Equal(-1, Arithmetic.Logarithm(2, 0.5), 12);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(5, 0)]
    [InlineData(5, -2)]
    [InlineData(5, 1)]
    public void Some_logarithms_are_not_defined(double value, double numberBase)
    {
        Assert.Throws<CalculatorException>(() => Arithmetic.Logarithm(value, numberBase));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(5, 120)]
    [InlineData(10, 3628800)]
    public void Takes_factorials(double value, double expected)
    {
        Assert.Equal(expected, Arithmetic.Factorial(value));
    }

    [Fact]
    public void The_factorial_needs_a_whole_number_in_range()
    {
        Assert.True(double.IsFinite(Arithmetic.Factorial(170)));
        Assert.Throws<CalculatorException>(() => Arithmetic.Factorial(171));
        Assert.Throws<CalculatorException>(() => Arithmetic.Factorial(-1));
        Assert.Throws<CalculatorException>(() => Arithmetic.Factorial(2.5));
    }

    [Theory]
    [InlineData(12, 18, 6)]
    [InlineData(-12, 18, 6)]
    [InlineData(17, 5, 1)]
    [InlineData(0, 4, 4)]
    [InlineData(4, 0, 4)]
    public void Finds_the_greatest_common_divisor(long left, long right, long expected)
    {
        Assert.Equal(expected, Arithmetic.GreatestCommonDivisor(left, right));
    }

    [Theory]
    [InlineData(4, 6, 12)]
    [InlineData(-4, 6, 12)]
    [InlineData(0, 6, 0)]
    [InlineData(6, 0, 0)]
    public void Finds_the_least_common_multiple(long left, long right, long expected)
    {
        Assert.Equal(expected, Arithmetic.LeastCommonMultiple(left, right));
    }

    [Theory]
    [InlineData(2.5, 0, 3)]
    [InlineData(-2.5, 0, -3)]
    [InlineData(2.4, 0, 2)]
    [InlineData(1.25, 1, 1.3)]
    [InlineData(1234.5678, 2, 1234.57)]
    [InlineData(0, 3, 0)]
    public void Rounds_half_away_from_zero(double value, int digits, double expected)
    {
        Assert.Equal(expected, Arithmetic.Round(value, digits), 12);
    }

    [Fact]
    public void Rounds_to_0_to_15_digits()
    {
        Assert.Equal(1, Arithmetic.Round(1, 15));
        Assert.Throws<CalculatorException>(() => Arithmetic.Round(1, -1));
        Assert.Throws<CalculatorException>(() => Arithmetic.Round(1, 16));
    }

    [Theory]
    [InlineData(-3, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(9, false)]
    [InlineData(97, true)]
    public void Knows_primes(long value, bool expected)
    {
        Assert.Equal(expected, Arithmetic.IsPrime(value));
    }
}
