package bank.application;

import bank.domain.LedgerEntry;
import java.util.List;
import java.util.UUID;

/** Keeps the bookings. */
public interface Ledger {
    void post(LedgerEntry entry);

    /** The bookings of an account, the oldest first. */
    List<LedgerEntry> forAccount(UUID accountId);
}
