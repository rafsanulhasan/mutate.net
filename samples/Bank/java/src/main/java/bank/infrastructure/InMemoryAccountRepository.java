package bank.infrastructure;

import bank.application.AccountRepository;
import bank.domain.Account;
import java.util.List;
import java.util.Optional;
import java.util.UUID;

/** Keeps the accounts in memory. */
public final class InMemoryAccountRepository extends InMemoryStore<Account> implements AccountRepository {
    public InMemoryAccountRepository(InfrastructureOptions options) {
        super(options);
    }

    @Override
    public Optional<Account> get(UUID id) {
        return find(id);
    }

    @Override
    public void add(Account account) {
        put(account.id(), account);
    }

    @Override
    public List<Account> byCustomer(UUID customerId) {
        return where(a -> a.customerId().equals(customerId));
    }

    @Override
    public List<Account> all() {
        return where(a -> true);
    }
}
