package bank;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;

/** Checks amounts by value, whatever their number of decimals. */
public final class Amounts {
    private Amounts() {
    }

    public static void assertAmount(String expected, BigDecimal actual) {
        assertEquals(new BigDecimal(expected).stripTrailingZeros(), actual.stripTrailingZeros());
    }

    public static void assertBetween(BigDecimal least, BigDecimal most, BigDecimal actual) {
        assertTrue(
            actual.compareTo(least) >= 0 && actual.compareTo(most) <= 0,
            () -> "expected " + least + " to " + most + " but was " + actual);
    }
}
