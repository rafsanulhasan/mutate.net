package bank.infrastructure;

import bank.application.Ledger;
import bank.domain.LedgerEntry;
import java.util.Comparator;
import java.util.List;
import java.util.UUID;

/** Keeps the bookings in memory. */
public final class InMemoryLedger extends InMemoryStore<LedgerEntry> implements Ledger {
    public InMemoryLedger(InfrastructureOptions options) {
        super(options);
    }

    @Override
    public void post(LedgerEntry entry) {
        put(entry.id(), entry);
    }

    @Override
    public List<LedgerEntry> forAccount(UUID accountId) {
        return where(e -> e.accountId().equals(accountId)).stream()
            .sorted(Comparator.comparing(LedgerEntry::bookedAt))
            .toList();
    }
}
