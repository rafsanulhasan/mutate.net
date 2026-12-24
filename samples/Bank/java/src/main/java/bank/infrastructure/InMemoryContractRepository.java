package bank.infrastructure;

import bank.application.ContractRepository;
import bank.application.ProductContract;
import java.util.List;
import java.util.UUID;

/** Keeps the contracts of one product in memory. */
public final class InMemoryContractRepository extends InMemoryStore<ProductContract> implements ContractRepository {
    private final String product;

    public InMemoryContractRepository(String product, InfrastructureOptions options) {
        super(options);
        this.product = product;
    }

    @Override
    public String product() {
        return product;
    }

    @Override
    public void add(ProductContract contract) {
        put(contract.id(), contract);
    }

    @Override
    public List<ProductContract> all() {
        return where(c -> true);
    }

    @Override
    public List<ProductContract> byCustomer(UUID customerId) {
        return where(c -> c.customerId().equals(customerId));
    }
}
