package bank.application.reporting;

import java.math.BigDecimal;

/** The active contracts of one product. */
public record ExposureLine(String product, int contracts, BigDecimal amount, BigDecimal averageRate) {
}
