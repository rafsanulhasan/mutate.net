using System.Globalization;

namespace Calculator;

/// <summary>Splits an expression into numbers, names and symbols.</summary>
public static class Tokenizer
{
    private const string Symbols = "+-*/%^!(),=";

    public static IReadOnlyList<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        int position = 0;
        while (position < text.Length)
        {
            char c = text[position];
            if (c == ' ' || c == '\t')
            {
                position++;
            }
            else if (IsDigit(c) || c == '.')
            {
                int end = NumberEnd(text, position);
                string number = text[position..end];
                if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                {
                    throw new CalculatorException($"'{number}' is not a number");
                }

                tokens.Add(new Token(TokenKind.Number, number, value, position));
                position = end;
            }
            else if (IsLetter(c))
            {
                int end = position + 1;
                while (end < text.Length && (IsLetter(text[end]) || IsDigit(text[end])))
                {
                    end++;
                }

                tokens.Add(new Token(TokenKind.Name, text[position..end], 0, position));
                position = end;
            }
            else if (Symbols.Contains(c))
            {
                tokens.Add(new Token(TokenKind.Symbol, c.ToString(), 0, position));
                position++;
            }
            else
            {
                throw new CalculatorException($"unexpected '{c}' at {position}");
            }
        }

        tokens.Add(new Token(TokenKind.End, "", 0, text.Length));
        return tokens;
    }

    /// <summary>The end of digits, an optional fraction and an optional exponent ("12.5e-3").</summary>
    private static int NumberEnd(string text, int start)
    {
        int end = start;
        while (end < text.Length && (IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        if (end < text.Length && text[end] == 'e')
        {
            int digits = end + 1;
            if (digits < text.Length && (text[digits] == '+' || text[digits] == '-'))
            {
                digits++;
            }

            if (digits < text.Length && IsDigit(text[digits]))
            {
                end = digits;
                while (end < text.Length && IsDigit(text[end]))
                {
                    end++;
                }
            }
        }

        return end;
    }

    private static bool IsDigit(char c) => c >= '0' && c <= '9';

    private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
}
