package bank.application.savings;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.util.List;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class SavingsCalculatorTest {
    private final SavingsCalculator calculator = new SavingsCalculator();

    @ParameterizedTest
    @CsvSource({
        "4999.00, 0, 0.0150",
        "5000.00, 12, 0.0190",
        "50000.00, 30, 0.0265",
        "100000.00, 36, 0.0265",
    })
    void annualRateFollowsTheBalanceTiers(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.annualRate(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "0.00, 0, 0.00",
        "5500.00, 0, 8.71",
        "51000.00, 30, 112.62",
    })
    void monthlyInterestIsRoundedToCents(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.monthlyInterest(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "999.00, 8, 4.75",
        "1000.00, 5, 0.00",
        "1010.00, 1005, 15.00",
    })
    void feeChargesLowBalancesAndExtraTransactionsUpToTheCap(BigDecimal balance, int transactions, String expected) {
        assertAmount(expected, calculator.fee(balance, transactions));
    }

    @Test
    void projectionCompoundsInterestLessFees() {
        assertAmount("5095.83", calculator.project(new BigDecimal("5000"), 12, 0));
    }

    @Test
    void interestScheduleHasALinePerMonth() {
        List<BigDecimal> schedule = calculator.interestSchedule(new BigDecimal("50000"), 3, 23);
        assertEquals(3, schedule.size());
        assertAmount("100.00", schedule.get(0));
        assertTrue(schedule.get(2).compareTo(schedule.get(0)) >= 0);
    }
}
