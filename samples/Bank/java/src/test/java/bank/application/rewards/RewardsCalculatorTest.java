package bank.application.rewards;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.util.List;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class RewardsCalculatorTest {
    private final RewardsCalculator calculator = new RewardsCalculator();

    @ParameterizedTest
    @CsvSource({
        "999.00, 0, 0.0050",
        "1000.00, 12, 0.0070",
        "10000.00, 30, 0.0100",
        "20000.00, 36, 0.0100",
    })
    void annualRateFollowsTheBalanceTiers(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.annualRate(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "0.00, 0, 0.00",
        "1500.00, 0, 0.88",
        "11000.00, 30, 9.17",
    })
    void monthlyInterestIsRoundedToCents(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.monthlyInterest(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "249.00, 13, 2.15",
        "250.00, 10, 0.00",
        "260.00, 1010, 6.00",
    })
    void feeChargesLowBalancesAndExtraTransactionsUpToTheCap(BigDecimal balance, int transactions, String expected) {
        assertAmount(expected, calculator.fee(balance, transactions));
    }

    @Test
    void projectionCompoundsInterestLessFees() {
        assertAmount("1007.03", calculator.project(new BigDecimal("1000"), 12, 0));
    }

    @Test
    void interestScheduleHasALinePerMonth() {
        List<BigDecimal> schedule = calculator.interestSchedule(new BigDecimal("10000"), 3, 23);
        assertEquals(3, schedule.size());
        assertAmount("7.08", schedule.get(0));
        assertTrue(schedule.get(2).compareTo(schedule.get(0)) >= 0);
    }
}
