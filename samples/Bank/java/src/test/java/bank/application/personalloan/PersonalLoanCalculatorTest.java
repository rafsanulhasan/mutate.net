package bank.application.personalloan;

import static bank.Amounts.assertAmount;
import static bank.Amounts.assertBetween;
import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.domain.RiskRating;
import java.math.BigDecimal;
import java.util.List;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class PersonalLoanCalculatorTest {
    private final PersonalLoanCalculator calculator = new PersonalLoanCalculator();

    @ParameterizedTest
    @CsvSource({
        "LOW, 12, 0.0690",
        "MEDIUM, 61, 0.0890",
        "HIGH, 60, 0.1090",
        "PROHIBITED, 72, 0.1540",
    })
    void aprAddsRiskAndLongTermMarginsWithinBounds(RiskRating risk, int months, String expected) {
        assertAmount(expected, calculator.apr(risk, months));
    }

    @ParameterizedTest
    @CsvSource({
        "10000.00, 12, 0.0500, 856.07",
        "250000.00, 240, 0.0400, 1514.95",
        "5000.00, 36, 0.1200, 166.07",
    })
    void monthlyPaymentAmortizesThePrincipal(BigDecimal principal, int months, BigDecimal rate, BigDecimal expected) {
        BigDecimal margin = new BigDecimal("0.02");
        assertBetween(expected.subtract(margin), expected.add(margin), calculator.monthlyPayment(principal, months, rate));
    }

    @Test
    void zeroRateSplitsThePrincipalEvenly() {
        assertAmount("100.00", calculator.monthlyPayment(new BigDecimal("1200"), 12, BigDecimal.ZERO));
    }

    @Test
    void nothingToPayWithoutPrincipalOrTerm() {
        BigDecimal rate = new BigDecimal("0.05");
        assertAmount("0", calculator.monthlyPayment(BigDecimal.ZERO, 12, rate));
        assertAmount("0", calculator.monthlyPayment(new BigDecimal("1000"), 0, rate));
    }

    @ParameterizedTest
    @CsvSource({
        "100.00, 4000.00, true",
        "1000.01, 4000.00, false",
    })
    void affordabilityComparesThePaymentWithIncome(BigDecimal payment, BigDecimal income, boolean expected) {
        assertEquals(expected, calculator.isAffordable(payment, income));
    }

    @Test
    void schedulePaysOffTheLoan() {
        List<AmortizationLine> lines = calculator.schedule(new BigDecimal("6000"), 24, new BigDecimal("0.06"));
        assertEquals(24, lines.size());
        assertAmount("0", lines.get(23).remaining());
        assertAmount("30.00", lines.get(0).interest());
        assertAmount("6000", lines.stream().map(AmortizationLine::principal).reduce(BigDecimal.ZERO, BigDecimal::add));
    }
}
