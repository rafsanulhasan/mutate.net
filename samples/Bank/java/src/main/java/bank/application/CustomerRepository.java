package bank.application;

import bank.domain.Customer;
import java.util.List;
import java.util.Optional;
import java.util.UUID;

/** Keeps the customers. */
public interface CustomerRepository {
    Optional<Customer> get(UUID id);

    void add(Customer customer);

    void update(Customer customer);

    List<Customer> all();
}
