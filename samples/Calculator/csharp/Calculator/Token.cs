namespace Calculator;

public enum TokenKind
{
    Number,
    Name,
    Symbol,
    End,
}

/// <summary>One piece of an expression, and where it starts.</summary>
public readonly record struct Token(TokenKind Kind, string Text, double Value, int Position);
