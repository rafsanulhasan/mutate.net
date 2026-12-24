package bank.application;

import java.math.BigDecimal;
import java.util.UUID;

/** A request for a product. */
public record ProductRequest(UUID customerId, BigDecimal amount, int termMonths, String currency, String purpose) {
    /** A request without a purpose. */
    public ProductRequest(UUID customerId, BigDecimal amount, int termMonths, String currency) {
        this(customerId, amount, termMonths, currency, "");
    }
}
