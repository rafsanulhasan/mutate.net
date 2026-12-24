package bank.domain;

import java.math.BigDecimal;
import java.util.UUID;

/** Thrown when an account cannot cover a debit. */
public final class InsufficientFundsException extends DomainException {
    private static final long serialVersionUID = 1L;

    private final BigDecimal requested;
    private final BigDecimal available;

    public InsufficientFundsException(UUID account, BigDecimal requested, BigDecimal available) {
        super("Account " + account + " has " + Formats.plain(available) + " available, " + Formats.plain(requested) + " requested.");
        this.requested = requested;
        this.available = available;
    }

    public BigDecimal requested() {
        return requested;
    }

    public BigDecimal available() {
        return available;
    }
}
