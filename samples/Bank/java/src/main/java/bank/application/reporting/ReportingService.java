package bank.application.reporting;

import bank.application.Clock;
import bank.application.ContractRepository;
import bank.application.CustomerRepository;
import bank.application.ProductContract;
import bank.domain.Customer;
import bank.domain.RiskRating;
import java.math.BigDecimal;
import java.math.RoundingMode;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;

/** Works out portfolio figures across products, for management reports. */
public final class ReportingService {
    private final List<ContractRepository> stores;
    private final CustomerRepository customers;
    private final Clock clock;

    /** Makes the service over the contracts of every product. */
    public ReportingService(List<ContractRepository> stores, CustomerRepository customers, Clock clock) {
        this.stores = stores;
        this.customers = customers;
        this.clock = clock;
    }

    /** Adds up the active contracts by product, with their average rate to 4 decimals. */
    public List<ExposureLine> exposure() {
        LocalDate today = clock.today();
        List<ExposureLine> lines = new ArrayList<>();
        for (ContractRepository store : stores.stream().sorted(Comparator.comparing(ContractRepository::product)).toList()) {
            int contracts = 0;
            BigDecimal amount = BigDecimal.ZERO;
            BigDecimal weighted = BigDecimal.ZERO;
            for (ProductContract contract : store.all()) {
                if (contract.isActiveOn(today)) {
                    contracts++;
                    amount = amount.add(contract.amount());
                    weighted = weighted.add(contract.rate().multiply(contract.amount()));
                }
            }

            if (contracts == 0) {
                continue;
            }

            BigDecimal averageRate = amount.signum() == 0 ? BigDecimal.ZERO : weighted.divide(amount, 4, RoundingMode.HALF_EVEN);
            lines.add(new ExposureLine(store.product(), contracts, amount, averageRate));
        }

        return lines;
    }

    /** Adds up the contracts by the rating of their customer; an unknown customer counts as high risk. */
    public Map<RiskRating, BigDecimal> exposureByRisk() {
        Map<UUID, RiskRating> risk = new HashMap<>();
        for (Customer customer : customers.all()) {
            risk.put(customer.id(), customer.risk());
        }

        Map<RiskRating, BigDecimal> totals = new EnumMap<>(RiskRating.class);
        for (ContractRepository store : stores) {
            for (ProductContract contract : store.all()) {
                RiskRating rating = risk.getOrDefault(contract.customerId(), RiskRating.HIGH);
                totals.merge(rating, contract.amount(), BigDecimal::add);
            }
        }

        return totals;
    }

    /** The customers with the largest contracts, the largest first. */
    public List<CustomerExposure> topCustomers(int count) {
        if (count <= 0) {
            throw new IllegalArgumentException("The count must be positive.");
        }

        Map<UUID, BigDecimal> amounts = new HashMap<>();
        for (ContractRepository store : stores) {
            for (ProductContract contract : store.all()) {
                amounts.merge(contract.customerId(), contract.amount(), BigDecimal::add);
            }
        }

        return amounts.entrySet().stream()
            .map(e -> new CustomerExposure(e.getKey(), e.getValue()))
            .sorted(Comparator.comparing(CustomerExposure::amount).reversed().thenComparing(CustomerExposure::customerId))
            .limit(count)
            .toList();
    }
}
