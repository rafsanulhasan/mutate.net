namespace Calculator.IntegrationTests;

/// <summary>
/// Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
/// parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.
/// </summary>
public sealed class WorksheetTests
{
    private readonly CalculatorSession _session = new();

    private double[] Type(params string[] lines) => [.. lines.Select(_session.Evaluate)];

    private string Mistake(string line) => Assert.Throws<CalculatorException>(() => _session.Evaluate(line)).Message;

    [Fact]
    public void A_right_triangle()
    {
        double[] results = Type("a = 3", "b = 4", "c = sqrt(a ^ 2 + b ^ 2)", "round(sin(1) ^ 2 + cos(1) ^ 2, 12)", "cos(1)", "c * +-2");
        Assert.Equal([3, 4, 5, 1, 0.5403023058681398, -10], results);
    }

    [Fact]
    public void A_loan_of_1000_over_3_years()
    {
        Type("rate = 0.069 / 12", "growth = (1 + rate) ^ 36", "payment = round(1000 * rate * growth / (growth - 1), 2)");
        Assert.Equal(30.83, _session.Answer);
        _session.MemoryAdd();
        Assert.Equal(109.88, _session.Evaluate("round(payment * 36 - 1000, 2)"));
        Assert.Equal(30.83, _session.MemoryRecall());
        Assert.Equal(4, _session.History.Count);
    }

    [Fact]
    public void Circles_and_growth_use_the_constants()
    {
        Assert.Equal([2, 12.57, 7.39], Type("A = 2", "round(pi * A ^ 2, 2)", "round(e ^ A, 2)"));
    }

    [Fact]
    public void Numbers_in_other_bases()
    {
        long answer = (long)_session.Evaluate("2 ^ 8 - 1");
        Assert.Equal("11111111", NumberBases.Format(answer, 2));
        Assert.Equal("FF", NumberBases.Format(answer, 16));
        Assert.Equal(_session.Answer, NumberBases.Parse("ff", 16));
    }

    [Fact]
    public void Whole_numbers()
    {
        Assert.Equal([0, 0, 0, 7, 12, 120], Type("lcm(0, 0)", "lcm(0, 5)", "lcm(5, 0)", "gcd(0, 7)", "lcm(-4, 6)", "5!"));
    }

    [Theory]
    [InlineData("sqrt(-1)", "the root of a negative number is not real")]
    [InlineData("ln(0)", "the logarithm is not defined")]
    [InlineData("log(2, 1)", "the logarithm is not defined")]
    [InlineData("(-1)!", "the factorial needs a whole number from 0 to 170")]
    [InlineData("171!", "the factorial needs a whole number from 0 to 170")]
    [InlineData("2.5!", "the factorial needs a whole number from 0 to 170")]
    [InlineData("(-8) ^ 0.5", "the power is not a real number")]
    [InlineData("round(1, 16)", "round to 0 to 15 digits")]
    [InlineData("round(1, -1)", "round to 0 to 15 digits")]
    [InlineData("round(1, 2, 3)", "wrong number of arguments for 'round'")]
    [InlineData("round()", "wrong number of arguments for 'round'")]
    [InlineData("log()", "wrong number of arguments for 'log'")]
    [InlineData("lcm(1)", "wrong number of arguments for 'lcm'")]
    [InlineData("lcm(1, 2, 3)", "wrong number of arguments for 'lcm'")]
    [InlineData("gcd(1, 2, 3)", "wrong number of arguments for 'gcd'")]
    [InlineData("mean()", "at least one value is needed")]
    [InlineData("min()", "at least one value is needed")]
    [InlineData("max()", "at least one value is needed")]
    [InlineData("median()", "at least one value is needed")]
    [InlineData("stdev()", "at least one value is needed")]
    [InlineData("1.2.3", "'1.2.3' is not a number")]
    [InlineData("2 $ 3", "unexpected '$' at 2")]
    public void A_mistake_is_explained_and_leaves_the_worksheet_as_it_was(string line, string message)
    {
        Type("x = 5");
        Assert.Equal(message, Mistake(line));
        Mistake("x = " + line);
        Assert.Equal(5, _session.Answer);
        Assert.Equal(5, _session.Evaluate("x"));
        Assert.Equal(["x = 5", "x"], _session.History.Select(h => h.Expression));
    }
}
