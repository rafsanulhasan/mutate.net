package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;

import java.util.List;
import java.util.stream.Stream;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

/**
 * Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
 * parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.
 */
@Tag("integration")
class WorksheetIntegrationTest {
    private final CalculatorSession session = new CalculatorSession();

    private List<Double> type(String... lines) {
        return Stream.of(lines).map(session::evaluate).toList();
    }

    @Test
    void aRightTriangle() {
        assertEquals(
            List.of(3.0, 4.0, 5.0, 1.0, 0.5403023058681398, -10.0),
            type("a = 3", "b = 4", "c = sqrt(a ^ 2 + b ^ 2)", "round(sin(1) ^ 2 + cos(1) ^ 2, 12)", "cos(1)", "c * +-2"));
    }

    @Test
    void aLoanOf1000Over3Years() {
        type("rate = 0.069 / 12", "growth = (1 + rate) ^ 36", "payment = round(1000 * rate * growth / (growth - 1), 2)");
        assertEquals(30.83, session.answer());
        session.memoryAdd();
        assertEquals(109.88, session.evaluate("round(payment * 36 - 1000, 2)"));
        assertEquals(30.83, session.memoryRecall());
        assertEquals(4, session.history().size());
    }

    @Test
    void circlesAndGrowthUseTheConstants() {
        assertEquals(List.of(2.0, 12.57, 7.39), type("A = 2", "round(pi * A ^ 2, 2)", "round(e ^ A, 2)"));
    }

    @Test
    void numbersInOtherBases() {
        long answer = (long) session.evaluate("2 ^ 8 - 1");
        assertEquals("11111111", NumberBases.format(answer, 2));
        assertEquals("FF", NumberBases.format(answer, 16));
        assertEquals(session.answer(), NumberBases.parse("ff", 16));
    }

    @Test
    void wholeNumbers() {
        assertEquals(
            List.of(0.0, 0.0, 0.0, 7.0, 12.0, 120.0),
            type("lcm(0, 0)", "lcm(0, 5)", "lcm(5, 0)", "gcd(0, 7)", "lcm(-4, 6)", "5!"));
    }

    @ParameterizedTest
    @CsvSource(delimiter = '|', quoteCharacter = '"', value = {
        "sqrt(-1)       | the root of a negative number is not real",
        "ln(0)          | the logarithm is not defined",
        "log(2, 1)      | the logarithm is not defined",
        "(-1)!          | the factorial needs a whole number from 0 to 170",
        "171!           | the factorial needs a whole number from 0 to 170",
        "2.5!           | the factorial needs a whole number from 0 to 170",
        "(-8) ^ 0.5     | the power is not a real number",
        "round(1, 16)   | round to 0 to 15 digits",
        "round(1, -1)   | round to 0 to 15 digits",
        "round(1, 2, 3) | wrong number of arguments for 'round'",
        "round()        | wrong number of arguments for 'round'",
        "log()          | wrong number of arguments for 'log'",
        "lcm(1)         | wrong number of arguments for 'lcm'",
        "lcm(1, 2, 3)   | wrong number of arguments for 'lcm'",
        "gcd(1, 2, 3)   | wrong number of arguments for 'gcd'",
        "mean()         | at least one value is needed",
        "min()          | at least one value is needed",
        "max()          | at least one value is needed",
        "median()       | at least one value is needed",
        "stdev()        | at least one value is needed",
        "1.2.3          | '1.2.3' is not a number",
        "2 $ 3          | unexpected '$' at 2",
    })
    void aMistakeIsExplainedAndLeavesTheWorksheetAsItWas(String line, String message) {
        session.evaluate("x = 5");
        assertFails(message, () -> session.evaluate(line));
        assertFails(() -> session.evaluate("x = " + line));

        assertEquals(5, session.answer());
        assertEquals(5, session.evaluate("x"));
        assertEquals(List.of(new HistoryEntry("x = 5", 5), new HistoryEntry("x", 5)), session.history());
    }
}
