package bank.domain;

import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;

/** An account, with its balance and status. */
public final class Account {
    private final UUID id;
    private final UUID customerId;
    private final String product;
    private final String currency;
    private final LocalDate openedOn;
    private BigDecimal overdraftLimit;
    private BigDecimal balance = BigDecimal.ZERO;
    private AccountStatus status = AccountStatus.OPEN;

    /** Opens an empty account. */
    public Account(UUID id, UUID customerId, String product, String currency, LocalDate openedOn, BigDecimal overdraftLimit) {
        this.id = id;
        this.customerId = customerId;
        this.product = product;
        this.currency = currency;
        this.openedOn = openedOn;
        this.overdraftLimit = overdraftLimit;
    }

    public UUID id() {
        return id;
    }

    public UUID customerId() {
        return customerId;
    }

    public String product() {
        return product;
    }

    public String currency() {
        return currency;
    }

    public LocalDate openedOn() {
        return openedOn;
    }

    /** How far the balance may go below zero. */
    public BigDecimal overdraftLimit() {
        return overdraftLimit;
    }

    public BigDecimal balance() {
        return balance;
    }

    public AccountStatus status() {
        return status;
    }

    /** What can be debited. */
    public BigDecimal available() {
        return balance.add(overdraftLimit);
    }

    public void credit(BigDecimal amount) {
        ensureOpen();
        if (amount.signum() <= 0) {
            throw new DomainException("A credit must be positive.");
        }

        balance = balance.add(amount);
    }

    public void debit(BigDecimal amount) {
        ensureOpen();
        if (amount.signum() <= 0) {
            throw new DomainException("A debit must be positive.");
        }

        if (amount.compareTo(available()) > 0) {
            throw new InsufficientFundsException(id, amount, available());
        }

        balance = balance.subtract(amount);
    }

    /** Stops bookings. */
    public void freeze() {
        if (status == AccountStatus.CLOSED) {
            throw new AccountNotOpenException(id, status);
        }

        status = AccountStatus.FROZEN;
    }

    /** Allows bookings again. */
    public void unfreeze() {
        if (status == AccountStatus.FROZEN) {
            status = AccountStatus.OPEN;
        }
    }

    /** Closes an empty account. */
    public void close() {
        if (balance.signum() != 0) {
            throw new DomainException("Account " + id + " still holds " + Formats.plain(balance) + ".");
        }

        status = AccountStatus.CLOSED;
    }

    public void changeOverdraft(BigDecimal limit) {
        if (limit.signum() < 0) {
            throw new DomainException("An overdraft limit cannot be negative.");
        }

        if (balance.compareTo(limit.negate()) < 0) {
            throw new DomainException("The balance is below the new limit.");
        }

        overdraftLimit = limit;
    }

    private void ensureOpen() {
        if (status != AccountStatus.OPEN) {
            throw new AccountNotOpenException(id, status);
        }
    }
}
