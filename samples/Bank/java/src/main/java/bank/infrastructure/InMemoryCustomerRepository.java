package bank.infrastructure;

import bank.application.CustomerRepository;
import bank.domain.Customer;
import java.util.List;
import java.util.Optional;
import java.util.UUID;

/** Keeps the customers in memory. */
public final class InMemoryCustomerRepository extends InMemoryStore<Customer> implements CustomerRepository {
    public InMemoryCustomerRepository(InfrastructureOptions options) {
        super(options);
    }

    @Override
    public Optional<Customer> get(UUID id) {
        return find(id);
    }

    @Override
    public void add(Customer customer) {
        put(customer.id(), customer);
    }

    @Override
    public void update(Customer customer) {
        put(customer.id(), customer);
    }

    @Override
    public List<Customer> all() {
        return where(c -> true);
    }
}
