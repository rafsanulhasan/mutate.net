package bank.domain;

import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;
import java.time.ZoneOffset;
import java.util.UUID;

/** One booking on an account. */
public record LedgerEntry(
    UUID id, UUID accountId, BigDecimal amount, String currency, EntryKind kind, Instant bookedAt, String description) {

    /** Whether the booking adds to the balance. */
    public boolean isCredit() {
        return kind == EntryKind.DEPOSIT || kind == EntryKind.TRANSFER_IN || kind == EntryKind.INTEREST;
    }

    /** The change of the balance. */
    public BigDecimal signedAmount() {
        return isCredit() ? amount : amount.negate();
    }

    /** The day of the booking, in UTC. */
    public LocalDate bookedOn() {
        return LocalDate.ofInstant(bookedAt, ZoneOffset.UTC);
    }
}
