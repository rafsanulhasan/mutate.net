namespace Calculator.UnitTests;

public sealed class TokenizerTests
{
    [Theory]
    [InlineData("7", 7)]
    [InlineData("12.5", 12.5)]
    [InlineData(".5", 0.5)]
    [InlineData("2e3", 2000)]
    [InlineData("25e-1", 2.5)]
    [InlineData("1e+2", 100)]
    [InlineData("90", 90)]
    public void Reads_a_number(string text, double value)
    {
        IReadOnlyList<Token> tokens = Tokenizer.Tokenize(text);

        Assert.Equal(2, tokens.Count);
        Assert.Equal(new Token(TokenKind.Number, text, value, 0), tokens[0]);
        Assert.Equal(new Token(TokenKind.End, "", 0, text.Length), tokens[1]);
    }

    [Fact]
    public void Splits_names_numbers_and_symbols()
    {
        IReadOnlyList<Token> tokens = Tokenizer.Tokenize("x_1 +\t2*Zz(a9)");

        Assert.Equal(["x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""], tokens.Select(t => t.Text));
        Assert.Equal([0, 4, 6, 7, 8, 10, 11, 13, 14], tokens.Select(t => t.Position));
        Assert.Equal(TokenKind.Name, tokens[0].Kind);
        Assert.Equal(TokenKind.Symbol, tokens[1].Kind);
    }

    [Fact]
    public void An_e_without_digits_is_a_name()
    {
        Assert.Equal(["2", "e", ""], Tokenizer.Tokenize("2e").Select(t => t.Text));
        Assert.Equal(["2", "e", "+", ""], Tokenizer.Tokenize("2e+").Select(t => t.Text));
    }

    [Theory]
    [InlineData("1.2.3", "'1.2.3' is not a number")]
    [InlineData(".", "'.' is not a number")]
    [InlineData("1 # 2", "unexpected '#' at 2")]
    public void Rejects_what_it_does_not_know(string text, string message)
    {
        Assert.Equal(message, Assert.Throws<CalculatorException>(() => Tokenizer.Tokenize(text)).Message);
    }
}
