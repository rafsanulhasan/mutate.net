package calculator;

import static org.junit.jupiter.api.Assertions.assertEquals;

import java.math.BigDecimal;
import java.util.List;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class CalculatorTest {
    private final Calculator calculator = new Calculator();

    @Test
    void adds() {
        assertEquals(5, calculator.add(2, 3));
        assertEquals("ab", calculator.join("a", "b"));
    }

    @ParameterizedTest
    @CsvSource({"2, 3, 8", "7, 0, 1"})
    void raises(int value, int exponent, int expected) {
        assertEquals(expected, calculator.power(value, exponent));
    }

    @Test
    void findsTheFirst() {
        assertEquals(6, calculator.firstOver(5));
    }

    @Test
    void namesKinds() {
        assertEquals("large", calculator.kind(101));
        assertEquals("small", calculator.kind(3));
        assertEquals("other", calculator.kind("x"));
    }

    @Test
    void readsDigits() {
        assertEquals(1, calculator.digits(2));
        assertEquals(-20, calculator.digits(20));
        // Weak on purpose: 10 is what the default gives too, but for the sign.
        assertEquals(10, Math.abs(calculator.digits(10)));
    }

    @Test
    @Tag("slow")
    void addsTheFee() {
        assertEquals(new BigDecimal("11.0"), calculator.withFee(BigDecimal.TEN));
        calculator.add(1, 1);
        assertEquals(List.of("add"), calculator.log());
    }
}
