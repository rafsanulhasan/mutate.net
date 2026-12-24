package bank.application;

import java.util.List;
import java.util.UUID;

/** Keeps the contracts of one product. */
public interface ContractRepository {
    String product();

    void add(ProductContract contract);

    List<ProductContract> all();

    List<ProductContract> byCustomer(UUID customerId);
}
