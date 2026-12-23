namespace Calculator;

/// <summary>The operations behind the keys.</summary>
public static class Arithmetic
{
    /// <summary>170! is the largest factorial a double holds.</summary>
    public const int LargestFactorial = 170;

    public static double Divide(double left, double right)
    {
        if (right == 0)
        {
            throw new CalculatorException("cannot divide by zero");
        }

        return left / right;
    }

    /// <summary>The remainder, with the sign of the divisor.</summary>
    public static double Modulo(double left, double right)
    {
        if (right == 0)
        {
            throw new CalculatorException("cannot divide by zero");
        }

        return left - (right * Math.Floor(left / right));
    }

    public static double Power(double value, double exponent)
    {
        if (value == 0 && exponent < 0)
        {
            throw new CalculatorException("cannot divide by zero");
        }

        double result = Math.Pow(value, exponent);
        if (double.IsNaN(result))
        {
            throw new CalculatorException("the power is not a real number");
        }

        return result;
    }

    public static double SquareRoot(double value)
    {
        if (value < 0)
        {
            throw new CalculatorException("the root of a negative number is not real");
        }

        return Math.Sqrt(value);
    }

    public static double Logarithm(double value, double numberBase)
    {
        if (value <= 0 || numberBase <= 0 || numberBase == 1)
        {
            throw new CalculatorException("the logarithm is not defined");
        }

        return Math.Log(value) / Math.Log(numberBase);
    }

    public static double Factorial(double value)
    {
        if (value < 0 || value != Math.Floor(value) || value > LargestFactorial)
        {
            throw new CalculatorException($"the factorial needs a whole number from 0 to {LargestFactorial}");
        }

        double result = 1;
        for (int i = 2; i <= value; i++)
        {
            result *= i;
        }

        return result;
    }

    public static long GreatestCommonDivisor(long left, long right)
    {
        long a = Math.Abs(left);
        long b = Math.Abs(right);
        while (b != 0)
        {
            long rest = a % b;
            a = b;
            b = rest;
        }

        return a;
    }

    public static long LeastCommonMultiple(long left, long right)
    {
        if (left == 0 || right == 0)
        {
            return 0;
        }

        return Math.Abs(left / GreatestCommonDivisor(left, right) * right);
    }

    /// <summary>Rounds half away from zero.</summary>
    public static double Round(double value, int digits)
    {
        if (digits < 0 || digits > 15)
        {
            throw new CalculatorException("round to 0 to 15 digits");
        }

        double scale = Math.Pow(10, digits);
        double shifted = Math.Floor((Math.Abs(value) * scale) + 0.5) / scale;
        return value < 0 ? -shifted : shifted;
    }

    public static bool IsPrime(long value)
    {
        if (value < 2)
        {
            return false;
        }

        for (long divisor = 2; divisor * divisor <= value; divisor++)
        {
            if (value % divisor == 0)
            {
                return false;
            }
        }

        return true;
    }
}
