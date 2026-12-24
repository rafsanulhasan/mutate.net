package calculator;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;

import org.junit.jupiter.api.function.Executable;

/** Checks for calculator errors. */
final class Errors {
    private Errors() {
    }

    static void assertFails(Executable action) {
        assertThrows(CalculatorException.class, action);
    }

    static void assertFails(String message, Executable action) {
        assertEquals(message, assertThrows(CalculatorException.class, action).getMessage());
    }
}
