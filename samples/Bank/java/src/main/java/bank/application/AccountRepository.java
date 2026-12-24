package bank.application;

import bank.domain.Account;
import java.util.List;
import java.util.Optional;
import java.util.UUID;

/** Keeps the accounts. */
public interface AccountRepository {
    Optional<Account> get(UUID id);

    void add(Account account);

    List<Account> byCustomer(UUID customerId);

    List<Account> all();
}
