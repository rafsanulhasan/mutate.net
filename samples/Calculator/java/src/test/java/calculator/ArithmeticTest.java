package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;

class ArithmeticTest {
    @Test
    void divides() {
        assertEquals(2.5, Arithmetic.divide(5, 2));
        assertFails("cannot divide by zero", () -> Arithmetic.divide(5, 0));
    }

    @Test
    void theRemainderHasTheSignOfTheDivisor() {
        assertEquals(1, Arithmetic.modulo(7, 3));
        assertEquals(-2, Arithmetic.modulo(7, -3));
        assertFails(() -> Arithmetic.modulo(7, 0));
    }

    @Test
    void raisesToAPower() {
        assertEquals(1024, Arithmetic.power(2, 10));
        assertEquals(0, Arithmetic.power(0, 2));
        assertEquals(1, Arithmetic.power(0, 0));
        assertFails("cannot divide by zero", () -> Arithmetic.power(0, -1));
        assertFails("the power is not a real number", () -> Arithmetic.power(-8, 0.5));
    }

    @Test
    void takesRoots() {
        assertEquals(3, Arithmetic.squareRoot(9));
        assertEquals(0, Arithmetic.squareRoot(0));
        assertFails(() -> Arithmetic.squareRoot(-1));
    }

    @Test
    void takesLogarithms() {
        assertEquals(5, Arithmetic.logarithm(32, 2), 1e-12);
        assertEquals(-1, Arithmetic.logarithm(2, 0.5), 1e-12);
    }

    @ParameterizedTest
    @CsvSource({"0, 10", "-1, 10", "5, 0", "5, -2", "5, 1"})
    void someLogarithmsAreNotDefined(double value, double base) {
        assertFails(() -> Arithmetic.logarithm(value, base));
    }

    @ParameterizedTest
    @CsvSource({"0, 1", "1, 1", "5, 120", "10, 3628800"})
    void takesFactorials(double value, double expected) {
        assertEquals(expected, Arithmetic.factorial(value));
    }

    @Test
    void takesTheLargestFactorial() {
        assertTrue(Double.isFinite(Arithmetic.factorial(170)));
    }

    @ParameterizedTest
    @ValueSource(doubles = {171, -1, 2.5})
    void theFactorialNeedsAWholeNumberInRange(double value) {
        assertFails(() -> Arithmetic.factorial(value));
    }

    @ParameterizedTest
    @CsvSource({"12, 18, 6", "-12, 18, 6", "17, 5, 1", "0, 4, 4", "4, 0, 4"})
    void findsTheGreatestCommonDivisor(long left, long right, long expected) {
        assertEquals(expected, Arithmetic.greatestCommonDivisor(left, right));
    }

    @ParameterizedTest
    @CsvSource({"4, 6, 12", "-4, 6, 12", "0, 6, 0", "6, 0, 0"})
    void findsTheLeastCommonMultiple(long left, long right, long expected) {
        assertEquals(expected, Arithmetic.leastCommonMultiple(left, right));
    }

    @ParameterizedTest
    @CsvSource({"2.5, 0, 3", "-2.5, 0, -3", "2.4, 0, 2", "1.25, 1, 1.3", "1234.5678, 2, 1234.57", "0, 3, 0"})
    void roundsHalfAwayFromZero(double value, int digits, double expected) {
        assertEquals(expected, Arithmetic.round(value, digits), 1e-12);
    }

    @Test
    void roundsTo0To15Digits() {
        assertEquals(1, Arithmetic.round(1, 15));
        assertFails(() -> Arithmetic.round(1, -1));
        assertFails(() -> Arithmetic.round(1, 16));
    }

    @ParameterizedTest
    @CsvSource({"-3, false", "1, false", "2, true", "3, true", "4, false", "9, false", "97, true"})
    void knowsPrimes(long value, boolean expected) {
        assertEquals(expected, Arithmetic.isPrime(value));
    }
}
