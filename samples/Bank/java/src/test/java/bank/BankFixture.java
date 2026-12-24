package bank;

import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.application.ProductRequest;
import bank.application.customers.RegisterCustomer;
import bank.domain.Account;
import bank.domain.Customer;
import bank.domain.LedgerEntry;
import bank.domain.Result;
import bank.domain.Segment;
import bank.infrastructure.InfrastructureOptions;
import java.math.BigDecimal;
import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.util.List;
import java.util.UUID;

/** A bank for tests, over the in-memory infrastructure, with helpers to fill it. */
public record BankFixture(Bank bank) {
    /** The time on the clock of the bank. */
    public static final Instant NOW = Instant.parse("2026-06-15T10:00:00Z");

    /** A bank with a small book of customers and products. */
    public static BankFixture seeded() {
        return withLatency(0).seed();
    }

    /** A bank with nothing in it. */
    public static BankFixture empty() {
        return withLatency(0);
    }

    /** An empty bank with a database-like delay on every repository call, for integration tests of 50 to 200 ms. */
    public static BankFixture slow() {
        return withLatency(12);
    }

    /** A bank for tests that open every product: a book, and a short delay, as against a local database. */
    public static BankFixture endToEnd() {
        return withLatency(2).seed();
    }

    private static BankFixture withLatency(int milliseconds) {
        return new BankFixture(Bank.create(new InfrastructureOptions(Duration.ofMillis(milliseconds), NOW)));
    }

    private BankFixture seed() {
        List<Segment> segments = List.of(Segment.PREMIER, Segment.RETAIL, Segment.RETAIL);
        for (int i = 0; i < 6; i++) {
            Customer customer = newCustomer("NL", segments.get(i % 3), String.valueOf(3000 + i * 500));
            require(bank.savings().open(request(customer, String.valueOf(1500 + i * 1000), 0)));
            require(bank.payments().open(request(customer, "250", 0)));
        }

        return this;
    }

    /** Registers a retail customer from NL, born in 1985 with an income of 4,000.00. */
    public Customer newCustomer() {
        return newCustomer("NL", Segment.RETAIL, "4000");
    }

    public Customer newCustomer(String country, Segment segment, String income) {
        String name = "Customer " + UUID.randomUUID().toString().substring(0, 8);
        LocalDate born = LocalDate.of(1985, 3, 1);
        return require(bank.customers().register(new RegisterCustomer(name, born, country, segment, new BigDecimal(income))));
    }

    /** Opens a current account for the customer and deposits an amount, if any. */
    public Account newAccount(UUID customerId, String currency, String deposit, String overdraft) {
        Account account = require(bank.accounts().open(customerId, "CUR", currency, new BigDecimal(overdraft)));
        BigDecimal amount = new BigDecimal(deposit);
        if (amount.signum() > 0) {
            require(bank.accounts().deposit(account.id(), amount, "salary"));
        }

        return account;
    }

    /** Registers a customer and opens every product. */
    public Customer customerWithEveryProduct() {
        Customer customer = newCustomer("NL", Segment.RETAIL, "6000");
        require(bank.savings().open(request(customer, "2000", 0)));
        require(bank.checking().open(request(customer, "2000", 0)));
        require(bank.termDeposit().open(request(customer, "2000", 12)));
        require(bank.rewards().open(request(customer, "2000", 0)));
        require(bank.mortgage().open(request(customer, "2000", 60)));
        require(bank.personalLoan().open(request(customer, "2000", 36)));
        require(bank.carLoan().open(request(customer, "2000", 36)));
        require(bank.creditCard().open(request(customer, "2000", 36)));
        require(bank.payments().open(request(customer, "500", 0)));
        require(bank.fraud().open(request(customer, "500", 0)));
        require(bank.foreignExchange().open(request(customer, "500", 0)));
        require(bank.compliance().open(request(customer, "500", 0)));
        return customer;
    }

    public BigDecimal balance(UUID accountId) {
        return bank.accountRepository().get(accountId).orElseThrow().balance();
    }

    /** The sum of the bookings on an account. */
    public BigDecimal booked(UUID accountId) {
        return bank.ledger().forAccount(accountId).stream()
            .map(LedgerEntry::signedAmount)
            .reduce(BigDecimal.ZERO, BigDecimal::add);
    }

    /** The value of a result that must be a success. */
    public static <T> T require(Result<T> result) {
        assertTrue(result.isSuccess(), () -> "got " + result.errors());
        return result.value();
    }

    private static ProductRequest request(Customer customer, String amount, int term) {
        return new ProductRequest(customer.id(), new BigDecimal(amount), term, "EUR");
    }
}
