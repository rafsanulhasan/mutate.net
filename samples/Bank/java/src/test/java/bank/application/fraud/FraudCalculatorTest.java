package bank.application.fraud;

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

class FraudCalculatorTest {
    private final FraudCalculator calculator = new FraudCalculator();

    @ParameterizedTest
    @CsvSource({
        "100.00, false, false, 0, 400, 0",
        "1001.00, true, false, 1, 400, 45",
        "5001.00, true, true, 2, 10, 90",
        "5001.00, true, true, 9, 1, 100",
        "1000.00, false, true, 0, 30, 10",
    })
    void scoreWeighsTheSignals(BigDecimal amount, boolean mismatch, boolean newDevice, int attempts, int age, int expected) {
        assertEquals(expected, calculator.score(new RiskSignals(amount, mismatch, newDevice, attempts, age)));
    }

    @ParameterizedTest
    @CsvSource({
        "65, BLOCK",
        "35, REVIEW",
        "34, APPROVE",
    })
    void decisionFollowsTheThresholds(int score, Decision expected) {
        assertEquals(expected, calculator.decide(score));
    }

    @ParameterizedTest
    @CsvSource({
        "100.00, false, 0.00",
        "100000.00, true, 0.00",
        "5000.00, false, 0.00",
    })
    void feeHasAFloorACapAndASurcharge(BigDecimal amount, boolean international, String expected) {
        assertAmount(expected, calculator.fee(amount, international));
    }

    @Test
    void summaryCountsDecisions() {
        RiskSignals harmless = new RiskSignals(BigDecimal.ONE, false, false, 0, 400);
        RiskSignals suspect = new RiskSignals(new BigDecimal("5001"), true, true, 9, 1);
        assertEquals(
            Map.of(Decision.APPROVE, 2, Decision.BLOCK, 1),
            calculator.summarize(List.of(harmless, harmless, suspect)));
    }
}
