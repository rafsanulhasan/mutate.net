package calculator;

/** The operations behind the keys. */
public final class Arithmetic {
    /** 170! is the largest factorial a double holds. */
    public static final int LARGEST_FACTORIAL = 170;

    private Arithmetic() {
    }

    public static double divide(double left, double right) {
        if (right == 0) {
            throw new CalculatorException("cannot divide by zero");
        }

        return left / right;
    }

    /** The remainder, with the sign of the divisor. */
    public static double modulo(double left, double right) {
        if (right == 0) {
            throw new CalculatorException("cannot divide by zero");
        }

        return left - right * Math.floor(left / right);
    }

    public static double power(double value, double exponent) {
        if (value == 0 && exponent < 0) {
            throw new CalculatorException("cannot divide by zero");
        }

        double result = Math.pow(value, exponent);
        if (Double.isNaN(result)) {
            throw new CalculatorException("the power is not a real number");
        }

        return result;
    }

    public static double squareRoot(double value) {
        if (value < 0) {
            throw new CalculatorException("the root of a negative number is not real");
        }

        return Math.sqrt(value);
    }

    public static double logarithm(double value, double base) {
        if (value <= 0 || base <= 0 || base == 1) {
            throw new CalculatorException("the logarithm is not defined");
        }

        return Math.log(value) / Math.log(base);
    }

    /** value! for whole numbers from 0 to {@link #LARGEST_FACTORIAL}. */
    public static double factorial(double value) {
        if (value < 0 || value != Math.floor(value) || value > LARGEST_FACTORIAL) {
            throw new CalculatorException("the factorial needs a whole number from 0 to " + LARGEST_FACTORIAL);
        }

        double result = 1;
        for (int i = 2; i <= value; i++) {
            result *= i;
        }

        return result;
    }

    public static long greatestCommonDivisor(long left, long right) {
        long a = Math.abs(left);
        long b = Math.abs(right);
        while (b != 0) {
            long rest = a % b;
            a = b;
            b = rest;
        }

        return a;
    }

    /** The smallest number both divide, or 0 if either is 0. */
    public static long leastCommonMultiple(long left, long right) {
        if (left == 0 || right == 0) {
            return 0;
        }

        return Math.abs(left / greatestCommonDivisor(left, right) * right);
    }

    /** Rounds half away from zero. */
    public static double round(double value, int digits) {
        if (digits < 0 || digits > 15) {
            throw new CalculatorException("round to 0 to 15 digits");
        }

        double scale = Math.pow(10, digits);
        double shifted = Math.floor(Math.abs(value) * scale + 0.5) / scale;
        return value < 0 ? -shifted : shifted;
    }

    public static boolean isPrime(long value) {
        if (value < 2) {
            return false;
        }

        for (long divisor = 2; divisor * divisor <= value; divisor++) {
            if (value % divisor == 0) {
                return false;
            }
        }

        return true;
    }
}
