namespace Calculator.UnitTests;

/// <summary>The parser and the functions, without a session around them.</summary>
public sealed class ExpressionTests
{
    private static readonly Dictionary<string, double> s_constants = new() { ["pi"] = Math.PI, ["e"] = Math.E };

    private static double Evaluate(string expression) => new Parser(Tokenizer.Tokenize(expression), s_constants).Evaluate();

    [Theory]
    [InlineData("1 + 2", 3)]
    [InlineData("7 - 2 - 1", 4)]
    [InlineData("2 + 3 * 4", 14)]
    [InlineData("(2 + 3) * 4", 20)]
    [InlineData("12 / 4 / 3", 1)]
    [InlineData("7 % 4", 3)]
    [InlineData("-7 % 4", 1)]
    [InlineData("-3 + 5", 2)]
    [InlineData("+3", 3)]
    [InlineData("--3", 3)]
    [InlineData("2 ^ 3 ^ 2", 512)]
    [InlineData("-2 ^ 2", -4)]
    [InlineData("2 ^ -1", 0.5)]
    [InlineData("3! + 1", 7)]
    [InlineData("3!!", 720)]
    [InlineData("2 * pi", 6.283185307179586)]
    public void Evaluates(string expression, double expected)
    {
        Assert.Equal(expected, Evaluate(expression), 12);
    }

    [Theory]
    [InlineData("sqrt(16)", 4)]
    [InlineData("abs(-3)", 3)]
    [InlineData("sin(0)", 0)]
    [InlineData("cos(0)", 1)]
    [InlineData("tan(0)", 0)]
    [InlineData("sin(1)", 0.8414709848078965)]
    [InlineData("tan(1)", 1.5574077246549023)]
    [InlineData("ln(e)", 1)]
    [InlineData("log(1000)", 3)]
    [InlineData("log(8, 2)", 3)]
    [InlineData("round(2.5)", 3)]
    [InlineData("round(2.345, 1)", 2.3)]
    [InlineData("gcd(12, 18)", 6)]
    [InlineData("lcm(4, 6)", 12)]
    [InlineData("sum()", 0)]
    [InlineData("sum(1, 2, 3)", 6)]
    [InlineData("mean(1, 2, 6)", 3)]
    [InlineData("median(5, 1, 3)", 3)]
    [InlineData("stdev(2, 4, 4, 4, 5, 5, 7, 9)", 2)]
    [InlineData("min(3, 1, 2)", 1)]
    [InlineData("max(1, 3, 2)", 3)]
    public void Calls_functions(string expression, double expected)
    {
        Assert.Equal(expected, Evaluate(expression), 12);
    }

    [Theory]
    [InlineData("", "the expression is not complete")]
    [InlineData("1 +", "the expression is not complete")]
    [InlineData("1 2", "unexpected '2' at 2")]
    [InlineData("* 2", "unexpected '*' at 0")]
    [InlineData("(1 + 2", "expected ')' at 6")]
    [InlineData("sum(1, 2", "expected ')' at 8")]
    [InlineData("nope", "unknown name 'nope'")]
    [InlineData("nope(1)", "unknown function 'nope'")]
    [InlineData("sqrt(1, 2)", "wrong number of arguments for 'sqrt'")]
    [InlineData("sqrt()", "wrong number of arguments for 'sqrt'")]
    [InlineData("log(1, 2, 3)", "wrong number of arguments for 'log'")]
    [InlineData("gcd(1)", "wrong number of arguments for 'gcd'")]
    [InlineData("1 / 0", "cannot divide by zero")]
    [InlineData("1 % 0", "cannot divide by zero")]
    public void Explains_what_is_wrong(string expression, string message)
    {
        Assert.Equal(message, Assert.Throws<CalculatorException>(() => Evaluate(expression)).Message);
    }
}
