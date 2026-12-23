namespace Calculator;

/// <summary>Whole numbers in base 2 to 36.</summary>
public static class NumberBases
{
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    public static string Format(long value, int numberBase)
    {
        RequireBase(numberBase);
        if (value == 0)
        {
            return "0";
        }

        string text = "";
        long rest = Math.Abs(value);
        while (rest > 0)
        {
            text = Digits[(int)(rest % numberBase)] + text;
            rest /= numberBase;
        }

        return value < 0 ? "-" + text : text;
    }

    public static long Parse(string text, int numberBase)
    {
        RequireBase(numberBase);
        bool negative = text.StartsWith('-');
        string digits = negative ? text[1..] : text;
        if (digits.Length == 0)
        {
            throw new CalculatorException("a number needs digits");
        }

        long value = 0;
        foreach (char c in digits.ToUpperInvariant())
        {
            int digit = Digits.IndexOf(c);
            if (digit < 0 || digit >= numberBase)
            {
                throw new CalculatorException($"'{c}' is not a digit in base {numberBase}");
            }

            value = (value * numberBase) + digit;
        }

        return negative ? -value : value;
    }

    private static void RequireBase(int numberBase)
    {
        if (numberBase < 2 || numberBase > 36)
        {
            throw new CalculatorException("the base must be 2 to 36");
        }
    }
}
