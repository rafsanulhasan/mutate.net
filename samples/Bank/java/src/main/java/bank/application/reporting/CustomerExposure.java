package bank.application.reporting;

import java.math.BigDecimal;
import java.util.UUID;

/** What one customer holds in contracts. */
public record CustomerExposure(UUID customerId, BigDecimal amount) {
}
