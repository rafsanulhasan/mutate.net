namespace Calculator.UnitTests;

public sealed class NumberBasesTests
{
    [Theory]
    [InlineData(10, 2, "1010")]
    [InlineData(255, 16, "FF")]
    [InlineData(-255, 16, "-FF")]
    [InlineData(35, 36, "Z")]
    [InlineData(0, 2, "0")]
    public void Formats_and_parses(long value, int numberBase, string text)
    {
        Assert.Equal(text, NumberBases.Format(value, numberBase));
        Assert.Equal(value, NumberBases.Parse(text, numberBase));
    }

    [Fact]
    public void Parses_lower_case()
    {
        Assert.Equal(255, NumberBases.Parse("ff", 16));
    }

    [Theory]
    [InlineData("", 10, "a number needs digits")]
    [InlineData("-", 10, "a number needs digits")]
    [InlineData("12", 2, "'2' is not a digit in base 2")]
    [InlineData("1?", 10, "'?' is not a digit in base 10")]
    [InlineData("1", 1, "the base must be 2 to 36")]
    [InlineData("1", 37, "the base must be 2 to 36")]
    public void Rejects_other_text(string text, int numberBase, string message)
    {
        Assert.Equal(message, Assert.Throws<CalculatorException>(() => NumberBases.Parse(text, numberBase)).Message);
    }

    [Fact]
    public void Formats_in_base_2_to_36_only()
    {
        Assert.Throws<CalculatorException>(() => NumberBases.Format(1, 1));
        Assert.Throws<CalculatorException>(() => NumberBases.Format(1, 37));
    }
}
