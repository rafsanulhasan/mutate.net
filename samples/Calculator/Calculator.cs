namespace Calculator;

public static class Calc
{
    public static int Add(int a, int b) => a + b;

    public static int Divide(int a, int b)
    {
        if (b == 0)
        {
            throw new DivideByZeroException();
        }

        return a / b;
    }

    public static bool IsEven(int value) => value % 2 == 0;

    public static int Clamp(int value, int min, int max)
    {
        if (value < min)
        {
            return min;
        }

        return value > max ? max : value;
    }

    public static string Describe(int value) => value switch
    {
        < 0 => "negative",
        0 => "zero",
        _ => $"positive {value}",
    };

    public static int SumOfEvens(IEnumerable<int> values) => values.Where(IsEven).Sum();

    public static int Largest(IReadOnlyList<int> values) => values.OrderBy(v => v).Last();

    public static int Power(int value, int exponent)
    {
        int result = 1;
        for (int i = 0; i < exponent; i++)
        {
            result *= value;
        }

        return result;
    }
}
