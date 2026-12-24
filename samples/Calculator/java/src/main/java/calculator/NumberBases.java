package calculator;

import java.util.Locale;

/** Whole numbers in base 2 to 36. */
public final class NumberBases {
    private static final String DIGITS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private NumberBases() {
    }

    public static String format(long value, int base) {
        requireBase(base);
        if (value == 0) {
            return "0";
        }

        String text = "";
        long rest = Math.absExact(value);
        while (rest > 0) {
            text = DIGITS.charAt((int) (rest % base)) + text;
            rest /= base;
        }

        return value < 0 ? "-" + text : text;
    }

    public static long parse(String text, int base) {
        requireBase(base);
        boolean negative = text.startsWith("-");
        String digits = negative ? text.substring(1) : text;
        if (digits.isEmpty()) {
            throw new CalculatorException("a number needs digits");
        }

        long value = 0;
        for (char c : digits.toUpperCase(Locale.ROOT).toCharArray()) {
            int digit = DIGITS.indexOf(c);
            if (digit < 0 || digit >= base) {
                throw new CalculatorException("'" + c + "' is not a digit in base " + base);
            }

            value = value * base + digit;
        }

        return negative ? -value : value;
    }

    private static void requireBase(int base) {
        if (base < 2 || base > 36) {
            throw new CalculatorException("the base must be 2 to 36");
        }
    }
}
