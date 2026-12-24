package bank.application.checking;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.util.List;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class CheckingCalculatorTest {
    private final CheckingCalculator calculator = new CheckingCalculator();

    @ParameterizedTest
    @CsvSource({
        "2499.00, 0, 0.0010",
        "2500.00, 12, 0.0015",
        "25000.00, 30, 0.0050",
        "50000.00, 36, 0.0050",
    })
    void annualRateFollowsTheBalanceTiers(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.annualRate(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "0.00, 0, 0.00",
        "3000.00, 0, 0.38",
        "26000.00, 30, 10.83",
    })
    void monthlyInterestIsRoundedToCents(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.monthlyInterest(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "499.00, 23, 7.80",
        "500.00, 20, 0.00",
        "510.00, 1020, 25.00",
    })
    void feeChargesLowBalancesAndExtraTransactionsUpToTheCap(BigDecimal balance, int transactions, String expected) {
        assertAmount(expected, calculator.fee(balance, transactions));
    }

    @Test
    void projectionCompoundsInterestLessFees() {
        assertAmount("2503.72", calculator.project(new BigDecimal("2500"), 12, 0));
    }

    @Test
    void interestScheduleHasALinePerMonth() {
        List<BigDecimal> schedule = calculator.interestSchedule(new BigDecimal("25000"), 3, 23);
        assertEquals(3, schedule.size());
        assertAmount("5.21", schedule.get(0));
        assertTrue(schedule.get(2).compareTo(schedule.get(0)) >= 0);
    }
}
