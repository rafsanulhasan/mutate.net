package bank.application.customers;

import bank.application.AccountRepository;
import bank.application.Clock;
import bank.application.CustomerRepository;
import bank.domain.Account;
import bank.domain.BankError;
import bank.domain.Customer;
import bank.domain.Result;
import bank.domain.RiskRating;
import bank.domain.Segment;
import java.math.BigDecimal;
import java.util.List;
import java.util.Set;
import java.util.UUID;

/** Registers customers and keeps their risk rating. */
public final class CustomerService {
    private static final Set<String> HOME_COUNTRIES = Set.of("NL", "BE", "DE", "LU");
    private static final BigDecimal HIGH_INCOME = new BigDecimal("50000");

    private final CustomerRepository customers;
    private final AccountRepository accounts;
    private final RegisterCustomerValidator validator = new RegisterCustomerValidator();
    private final Clock clock;

    public CustomerService(CustomerRepository customers, AccountRepository accounts, Clock clock) {
        this.customers = customers;
        this.accounts = accounts;
        this.clock = clock;
    }

    /** Stores a new customer with an initial risk rating. */
    public Result<Customer> register(RegisterCustomer request) {
        List<BankError> errors = validator.validate(request);
        if (!errors.isEmpty()) {
            return Result.fail(errors);
        }

        if (request.dateOfBirth().isAfter(clock.today())) {
            return Result.fail("dob.future", "The date of birth is in the future.");
        }

        Customer customer = new Customer(
            UUID.randomUUID(),
            request.name().strip(),
            request.dateOfBirth(),
            request.country(),
            initialRisk(request),
            request.segment(),
            request.monthlyIncome());
        customers.add(customer);
        return Result.ok(customer);
    }

    /** Adds up points for the country, the segment and the income. */
    public static RiskRating initialRisk(RegisterCustomer request) {
        int points = 0;
        if (!HOME_COUNTRIES.contains(request.country())) {
            points += 2;
        }

        if (request.segment() == Segment.BUSINESS) {
            points++;
        }

        if (request.monthlyIncome().signum() == 0) {
            points++;
        } else if (request.monthlyIncome().compareTo(HIGH_INCOME) > 0) {
            points += 2;
        }

        return switch (points) {
            case 0 -> RiskRating.LOW;
            case 1, 2 -> RiskRating.MEDIUM;
            default -> RiskRating.HIGH;
        };
    }

    /** Raises the rating of deeply overdrawn customers and lowers that of customers in good standing. */
    public Result<Customer> reviewRisk(UUID customerId) {
        Customer customer = customers.get(customerId).orElse(null);
        if (customer == null) {
            return Result.fail(BankError.notFound("customer"));
        }

        List<Account> held = accounts.byCustomer(customerId);
        BigDecimal overdrawn = BigDecimal.ZERO;
        for (Account account : held) {
            if (account.balance().signum() < 0) {
                overdrawn = overdrawn.add(account.balance().negate());
            }
        }

        RiskRating rating = customer.risk();
        BigDecimal threeIncomes = customer.monthlyIncome().multiply(BigDecimal.valueOf(3));
        if (overdrawn.compareTo(threeIncomes) > 0 && !rating.isAtLeast(RiskRating.HIGH)) {
            rating = rating.raised();
        } else if (overdrawn.signum() == 0 && held.size() >= 2 && rating == RiskRating.MEDIUM) {
            rating = RiskRating.LOW;
        }

        Customer updated = customer.withRisk(rating);
        customers.update(updated);
        return Result.ok(updated);
    }
}
