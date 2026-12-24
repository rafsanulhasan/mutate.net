package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;

import java.util.List;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

@Tag("integration")
class CalculatorSessionIntegrationTest {
    private final CalculatorSession session = new CalculatorSession();

    @Test
    void keepsTheLastAnswer() {
        assertEquals(0, session.answer());
        session.evaluate("6 * 7");
        assertEquals(42, session.answer());
        assertEquals(43, session.evaluate("ans + 1"));
    }

    @Test
    void keepsVariables() {
        assertEquals(6, session.evaluate("x = 2 * 3"));
        assertEquals(36, session.evaluate("x ^ 2"));
        assertEquals(7, session.evaluate("x = x + 1"));
        assertEquals(7, session.evaluate("x"));
    }

    @ParameterizedTest
    @ValueSource(strings = {"pi", "e", "ans"})
    void constantsCannotBeChanged(String name) {
        assertFails("'" + name + "' cannot be changed", () -> session.evaluate(name + " = 1"));
    }

    @Test
    void anAssignmentNeedsANameAndAValue() {
        assertFails(() -> session.evaluate("1 = 2"));
        assertFails(() -> session.evaluate("x ="));
    }

    @Test
    void theMemoryAddsSubtractsRecallsAndClears() {
        session.evaluate("5");
        session.memoryAdd();
        session.memoryAdd();
        session.evaluate("3");
        session.memorySubtract();
        assertEquals(7, session.memory());
        assertEquals(7, session.memoryRecall());
        assertEquals(7, session.answer());
        session.memoryClear();
        assertEquals(0, session.memory());
    }

    @Test
    void keepsAHistory() {
        session.evaluate(" 1 + 1 ");
        session.evaluate("y = 5");
        assertEquals(List.of(new HistoryEntry("1 + 1", 2), new HistoryEntry("y = 5", 5)), session.history());
        session.clearHistory();
        assertEquals(List.of(), session.history());
    }

    @Test
    void theHistoryDropsItsOldestLine() {
        for (int i = 1; i <= CalculatorSession.HISTORY_LIMIT; i++) {
            session.evaluate(String.valueOf(i));
        }

        assertEquals(20, session.history().size());
        assertEquals(1, session.history().get(0).result());

        session.evaluate("21");
        assertEquals(20, session.history().size());
        assertEquals(2, session.history().get(0).result());
        assertEquals(21, session.history().get(19).result());
    }
}
