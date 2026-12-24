package bank.application.personalloan;

import java.math.BigDecimal;

/** One month of a repayment schedule. */
public record AmortizationLine(int month, BigDecimal payment, BigDecimal interest, BigDecimal principal, BigDecimal remaining) {
}
