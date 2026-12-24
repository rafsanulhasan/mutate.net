package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;

import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class NumberBasesTest {
    @ParameterizedTest
    @CsvSource({"10, 2, 1010", "255, 16, FF", "-255, 16, -FF", "35, 36, Z", "0, 2, 0"})
    void formatsAndParses(long value, int base, String text) {
        assertEquals(text, NumberBases.format(value, base));
        assertEquals(value, NumberBases.parse(text, base));
    }

    @Test
    void parsesLowerCase() {
        assertEquals(255, NumberBases.parse("ff", 16));
    }

    @ParameterizedTest
    @CsvSource(quoteCharacter = '"', value = {
        "\"\", 10, a number needs digits",
        "-, 10, a number needs digits",
        "12, 2, '2' is not a digit in base 2",
        "1?, 10, '?' is not a digit in base 10",
        "1, 1, the base must be 2 to 36",
        "1, 37, the base must be 2 to 36",
    })
    void rejectsOtherText(String text, int base, String message) {
        assertFails(message, () -> NumberBases.parse(text, base));
    }

    @Test
    void formatsInBase2To36Only() {
        assertFails(() -> NumberBases.format(1, 1));
        assertFails(() -> NumberBases.format(1, 37));
    }
}
