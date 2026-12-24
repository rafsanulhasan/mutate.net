package bank.application.termdeposit;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.util.List;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class TermDepositCalculatorTest {
    private final TermDepositCalculator calculator = new TermDepositCalculator();

    @ParameterizedTest
    @CsvSource({
        "9999.00, 0, 0.0250",
        "10000.00, 12, 0.0275",
        "100000.00, 30, 0.0325",
        "200000.00, 36, 0.0325",
    })
    void annualRateFollowsTheBalanceTiers(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.annualRate(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "0.00, 0, 0.00",
        "10500.00, 0, 24.06",
        "101000.00, 30, 273.54",
    })
    void monthlyInterestIsRoundedToCents(BigDecimal balance, int tenure, String expected) {
        assertAmount(expected, calculator.monthlyInterest(balance, tenure));
    }

    @ParameterizedTest
    @CsvSource({
        "-1.00, 3, 15.00",
        "0.00, 0, 0.00",
        "10.00, 1000, 50.00",
    })
    void feeChargesLowBalancesAndExtraTransactionsUpToTheCap(BigDecimal balance, int transactions, String expected) {
        assertAmount(expected, calculator.fee(balance, transactions));
    }

    @Test
    void projectionCompoundsInterestLessFees() {
        assertAmount("10278.49", calculator.project(new BigDecimal("10000"), 12, 0));
    }

    @Test
    void interestScheduleHasALinePerMonth() {
        List<BigDecimal> schedule = calculator.interestSchedule(new BigDecimal("100000"), 3, 23);
        assertEquals(3, schedule.size());
        assertAmount("250.00", schedule.get(0));
        assertTrue(schedule.get(2).compareTo(schedule.get(0)) >= 0);
    }
}
