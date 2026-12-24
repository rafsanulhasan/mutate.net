package calculator;

import java.math.BigDecimal;
import java.util.ArrayList;
import java.util.List;

/** Code that is easy to break when mutants are placed: constants, patterns, endless loops and assignment rules. */
public final class Calculator {
    private static final int BASE = 5 * 2;
    private static final int LIMIT = Math.max(100, 50);
    private final List<String> log = new ArrayList<>();

    public int add(int a, int b) {
        log.add("add");
        return a + b;
    }

    public String join(String a, String b) {
        return a + b;
    }

    public int power(int value, int exponent) {
        int result = 1;
        for (int i = 0; i < exponent; i++) {
            result *= value;
        }

        return result;
    }

    public int firstOver(int minimum) {
        int n = 0;
        while (true) {
            n += 3;
            if (n <= minimum) {
                continue;
            }

            return n;
        }
    }

    public String kind(Object value) {
        if (value instanceof Integer number && number > LIMIT) {
            return "large";
        }

        final String kind;
        if (value instanceof Integer) {
            kind = "small";
        } else {
            kind = "other";
        }

        return kind;
    }

    public int digits(int code) {
        switch (code) {
            case BASE:
                return 10;
            case 1:
            case 2:
                return code - 1;
            default:
                break;
        }

        return code > 0 ? -code : code;
    }

    public BigDecimal withFee(BigDecimal amount) {
        return amount.add(amount.multiply(new BigDecimal("0.1")));
    }

    public List<String> log() {
        return log;
    }

    public boolean unused(int a) {
        return a == 3 || !log.isEmpty();
    }
}
