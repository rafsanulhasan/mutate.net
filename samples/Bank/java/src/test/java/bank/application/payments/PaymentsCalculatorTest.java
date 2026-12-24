package bank.application.payments;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.application.Decision;
import bank.application.RiskSignals;
import java.math.BigDecimal;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class PaymentsCalculatorTest {
    private final PaymentsCalculator calculator = new PaymentsCalculator();

    @ParameterizedTest
    @CsvSource({
        "100.00, false, false, 0, 400, 0",
        "2501.00, true, false, 1, 400, 45",
        "10001.00, true, true, 2, 10, 90",
        "10001.00, true, true, 9, 1, 100",
        "2500.00, false, true, 0, 30, 10",
    })
    void scoreWeighsTheSignals(BigDecimal amount, boolean mismatch, boolean newDevice, int attempts, int age, int expected) {
        assertEquals(expected, calculator.score(new RiskSignals(amount, mismatch, newDevice, attempts, age)));
    }

    @ParameterizedTest
    @CsvSource({
        "70, BLOCK",
        "40, REVIEW",
        "39, APPROVE",
    })
    void decisionFollowsTheThresholds(int score, Decision expected) {
        assertEquals(expected, calculator.decide(score));
    }

    @ParameterizedTest
    @CsvSource({
        "100.00, false, 0.50",
        "100000.00, true, 25.00",
        "5000.00, false, 7.50",
    })
    void feeHasAFloorACapAndASurcharge(BigDecimal amount, boolean international, String expected) {
        assertAmount(expected, calculator.fee(amount, international));
    }

    @Test
    void summaryCountsDecisions() {
        RiskSignals harmless = new RiskSignals(BigDecimal.ONE, false, false, 0, 400);
        RiskSignals suspect = new RiskSignals(new BigDecimal("10001"), true, true, 9, 1);
        assertEquals(
            Map.of(Decision.APPROVE, 2, Decision.BLOCK, 1),
            calculator.summarize(List.of(harmless, harmless, suspect)));
    }
}
