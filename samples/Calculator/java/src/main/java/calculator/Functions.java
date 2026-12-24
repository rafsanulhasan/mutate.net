package calculator;

import java.util.List;

/** The functions an expression can call, by name. */
public final class Functions {
    private Functions() {
    }

    public static double call(String name, List<Double> arguments) {
        switch (name) {
            case "sqrt":
                return Arithmetic.squareRoot(single(name, arguments));
            case "abs":
                return Math.abs(single(name, arguments));
            case "sin":
                return Math.sin(single(name, arguments));
            case "cos":
                return Math.cos(single(name, arguments));
            case "tan":
                return Math.tan(single(name, arguments));
            case "ln":
                return Arithmetic.logarithm(single(name, arguments), Math.E);
            case "log":
                requireCount(name, arguments, 1, 2);
                return Arithmetic.logarithm(arguments.get(0), arguments.size() == 2 ? arguments.get(1) : 10);
            case "round":
                requireCount(name, arguments, 1, 2);
                return Arithmetic.round(arguments.get(0), arguments.size() == 2 ? arguments.get(1).intValue() : 0);
            case "gcd":
                requireCount(name, arguments, 2, 2);
                return Arithmetic.greatestCommonDivisor(arguments.get(0).longValue(), arguments.get(1).longValue());
            case "lcm":
                requireCount(name, arguments, 2, 2);
                return Arithmetic.leastCommonMultiple(arguments.get(0).longValue(), arguments.get(1).longValue());
            case "sum":
                return Statistics.sum(arguments);
            case "mean":
                return Statistics.mean(arguments);
            case "median":
                return Statistics.median(arguments);
            case "stdev":
                return Statistics.standardDeviation(arguments);
            case "min":
                return Statistics.smallest(arguments);
            case "max":
                return Statistics.largest(arguments);
            default:
                throw new CalculatorException("unknown function '" + name + "'");
        }
    }

    private static double single(String name, List<Double> arguments) {
        requireCount(name, arguments, 1, 1);
        return arguments.get(0);
    }

    private static void requireCount(String name, List<Double> arguments, int least, int most) {
        if (arguments.size() < least || arguments.size() > most) {
            throw new CalculatorException("wrong number of arguments for '" + name + "'");
        }
    }
}
