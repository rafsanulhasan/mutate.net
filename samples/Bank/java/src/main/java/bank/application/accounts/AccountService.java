package bank.application.accounts;

import bank.application.AccountRepository;
import bank.application.Clock;
import bank.application.CustomerRepository;
import bank.application.Ledger;
import bank.domain.Account;
import bank.domain.AccountStatus;
import bank.domain.BankError;
import bank.domain.Currencies;
import bank.domain.Customer;
import bank.domain.EntryKind;
import bank.domain.Formats;
import bank.domain.LedgerEntry;
import bank.domain.Result;
import bank.domain.RiskRating;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.Comparator;
import java.util.List;
import java.util.UUID;

/** Opens accounts and books deposits and withdrawals. */
public final class AccountService {
    /** The most a customer takes off an account in a day. */
    public static final BigDecimal DAILY_WITHDRAWAL_LIMIT = new BigDecimal("5000");

    private static final int MAX_OPEN_ACCOUNTS = 10;

    private final CustomerRepository customers;
    private final AccountRepository accounts;
    private final Ledger ledger;
    private final Clock clock;

    public AccountService(CustomerRepository customers, AccountRepository accounts, Ledger ledger, Clock clock) {
        this.customers = customers;
        this.accounts = accounts;
        this.ledger = ledger;
        this.clock = clock;
    }

    /** Opens an account for a customer. */
    public Result<Account> open(UUID customerId, String product, String currency, BigDecimal overdraft) {
        Customer customer = customers.get(customerId).orElse(null);
        if (customer == null) {
            return Result.fail(BankError.notFound("customer"));
        }

        if (!Currencies.isSupported(currency)) {
            return Result.fail("currency.unsupported", currency + " is not supported.");
        }

        LocalDate today = clock.today();
        if (overdraft.signum() > 0 && (customer.risk().isAtLeast(RiskRating.HIGH) || !customer.isAdultOn(today))) {
            return Result.fail("overdraft.notAllowed", "No overdraft for this customer.");
        }

        long open = accounts.byCustomer(customerId).stream().filter(a -> a.status() != AccountStatus.CLOSED).count();
        if (open >= MAX_OPEN_ACCOUNTS) {
            return Result.fail("account.tooMany", "A customer may hold at most " + MAX_OPEN_ACCOUNTS + " open accounts.");
        }

        Account account = new Account(UUID.randomUUID(), customerId, product, currency, today, overdraft);
        accounts.add(account);
        return Result.ok(account);
    }

    /** Adds to an account and returns the new balance. */
    public Result<BigDecimal> deposit(UUID accountId, BigDecimal amount, String description) {
        if (amount.signum() <= 0) {
            return Result.fail("amount.positive", "The amount must be positive.");
        }

        Account account = accounts.get(accountId).orElse(null);
        if (account == null) {
            return Result.fail(BankError.notFound("account"));
        }

        if (account.status() != AccountStatus.OPEN) {
            return Result.fail("account.notOpen", "The account is " + account.status().label() + ".");
        }

        account.credit(amount);
        post(account, amount, EntryKind.DEPOSIT, description);
        return Result.ok(account.balance());
    }

    /** Takes off an account, within the daily limit, and returns the new balance. */
    public Result<BigDecimal> withdraw(UUID accountId, BigDecimal amount, String description) {
        if (amount.signum() <= 0) {
            return Result.fail("amount.positive", "The amount must be positive.");
        }

        Account account = accounts.get(accountId).orElse(null);
        if (account == null) {
            return Result.fail(BankError.notFound("account"));
        }

        if (account.status() != AccountStatus.OPEN) {
            return Result.fail("account.notOpen", "The account is " + account.status().label() + ".");
        }

        LocalDate today = clock.today();
        BigDecimal withdrawn = BigDecimal.ZERO;
        for (LedgerEntry entry : ledger.forAccount(accountId)) {
            if (entry.kind() == EntryKind.WITHDRAWAL && entry.bookedOn().equals(today)) {
                withdrawn = withdrawn.add(entry.amount());
            }
        }

        if (withdrawn.add(amount).compareTo(DAILY_WITHDRAWAL_LIMIT) > 0) {
            return Result.fail("limit.daily", "The daily limit of " + Formats.plain(DAILY_WITHDRAWAL_LIMIT) + " would be exceeded.");
        }

        if (amount.compareTo(account.available()) > 0) {
            return Result.fail("funds.insufficient", "Only " + Formats.plain(account.available()) + " is available.");
        }

        account.debit(amount);
        post(account, amount, EntryKind.WITHDRAWAL, description);
        return Result.ok(account.balance());
    }

    /** The accounts of a customer that are not closed, by product and then the highest balance first. */
    public List<AccountSummary> summaries(UUID customerId) {
        return accounts.byCustomer(customerId).stream()
            .filter(a -> a.status() != AccountStatus.CLOSED)
            .sorted(Comparator.comparing(Account::product).thenComparing(Account::balance, Comparator.reverseOrder()))
            .map(a -> new AccountSummary(a.id(), a.product(), a.currency(), a.balance(), a.available(), a.status()))
            .toList();
    }

    /** Closes an empty account. */
    public Result<Account> close(UUID accountId) {
        Account account = accounts.get(accountId).orElse(null);
        if (account == null) {
            return Result.fail(BankError.notFound("account"));
        }

        if (account.balance().signum() != 0) {
            return Result.fail("account.notEmpty", "Empty the account before closing it.");
        }

        account.close();
        return Result.ok(account);
    }

    private void post(Account account, BigDecimal amount, EntryKind kind, String description) {
        ledger.post(new LedgerEntry(UUID.randomUUID(), account.id(), amount, account.currency(), kind, clock.now(), description));
    }
}
