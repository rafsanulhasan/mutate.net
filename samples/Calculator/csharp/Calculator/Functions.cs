namespace Calculator;

/// <summary>The functions an expression can call, by name.</summary>
public static class Functions
{
    public static double Call(string name, IReadOnlyList<double> arguments)
    {
        switch (name)
        {
            case "sqrt":
                return Arithmetic.SquareRoot(Single(name, arguments));
            case "abs":
                return Math.Abs(Single(name, arguments));
            case "sin":
                return Math.Sin(Single(name, arguments));
            case "cos":
                return Math.Cos(Single(name, arguments));
            case "tan":
                return Math.Tan(Single(name, arguments));
            case "ln":
                return Arithmetic.Logarithm(Single(name, arguments), Math.E);
            case "log":
                RequireCount(name, arguments, 1, 2);
                return Arithmetic.Logarithm(arguments[0], arguments.Count == 2 ? arguments[1] : 10);
            case "round":
                RequireCount(name, arguments, 1, 2);
                return Arithmetic.Round(arguments[0], arguments.Count == 2 ? (int)arguments[1] : 0);
            case "gcd":
                RequireCount(name, arguments, 2, 2);
                return Arithmetic.GreatestCommonDivisor((long)arguments[0], (long)arguments[1]);
            case "lcm":
                RequireCount(name, arguments, 2, 2);
                return Arithmetic.LeastCommonMultiple((long)arguments[0], (long)arguments[1]);
            case "sum":
                return Statistics.Sum(arguments);
            case "mean":
                return Statistics.Mean(arguments);
            case "median":
                return Statistics.Median(arguments);
            case "stdev":
                return Statistics.StandardDeviation(arguments);
            case "min":
                return Statistics.Smallest(arguments);
            case "max":
                return Statistics.Largest(arguments);
            default:
                throw new CalculatorException($"unknown function '{name}'");
        }
    }

    private static double Single(string name, IReadOnlyList<double> arguments)
    {
        RequireCount(name, arguments, 1, 1);
        return arguments[0];
    }

    private static void RequireCount(string name, IReadOnlyList<double> arguments, int least, int most)
    {
        if (arguments.Count < least || arguments.Count > most)
        {
            throw new CalculatorException($"wrong number of arguments for '{name}'");
        }
    }
}
