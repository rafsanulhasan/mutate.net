package bank.application.transfers;

import bank.application.AccountRepository;
import bank.application.Clock;
import bank.application.CustomerRepository;
import bank.application.ExchangeRates;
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
import java.math.RoundingMode;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;
import java.util.UUID;

/** Moves money between accounts, across currencies, with fees and limits. */
public final class TransferService {
    public static final BigDecimal INSTANT_FEE = new BigDecimal("0.50");
    public static final BigDecimal FOREIGN_FEE_RATE = new BigDecimal("0.0025");
    public static final BigDecimal MINIMUM_FOREIGN_FEE = new BigDecimal("2.00");
    public static final BigDecimal LARGE_TRANSFER = new BigDecimal("15000");

    private static final int MAX_REFERENCE_LENGTH = 140;

    private final AccountRepository accounts;
    private final CustomerRepository customers;
    private final Ledger ledger;
    private final ExchangeRates rates;
    private final Clock clock;

    public TransferService(
        AccountRepository accounts, CustomerRepository customers, Ledger ledger, ExchangeRates rates, Clock clock) {
        this.accounts = accounts;
        this.customers = customers;
        this.ledger = ledger;
        this.rates = rates;
        this.clock = clock;
    }

    /** Moves an amount from one account to another. */
    public Result<TransferReceipt> transfer(TransferRequest request) {
        if (request.amount().signum() <= 0) {
            return Result.fail("amount.positive", "The amount must be positive.");
        }

        if (request.from().equals(request.to())) {
            return Result.fail("transfer.sameAccount", "Pick two different accounts.");
        }

        if (request.reference().isBlank() || request.reference().length() > MAX_REFERENCE_LENGTH) {
            return Result.fail("reference.invalid", "A reference of 1 to 140 characters is required.");
        }

        Account from = accounts.get(request.from()).orElse(null);
        Account to = accounts.get(request.to()).orElse(null);
        if (from == null || to == null) {
            return Result.fail(BankError.notFound("account"));
        }

        if (from.status() != AccountStatus.OPEN || to.status() != AccountStatus.OPEN) {
            return Result.fail("account.notOpen", "Both accounts must be open.");
        }

        Customer owner = customers.get(from.customerId()).orElse(null);
        if (owner == null) {
            return Result.fail(BankError.notFound("customer"));
        }

        if (request.amount().compareTo(LARGE_TRANSFER) >= 0 && owner.risk().isAtLeast(RiskRating.HIGH)) {
            return Result.fail("transfer.review", "Large transfers of high-risk customers need a review.");
        }

        BigDecimal rate = BigDecimal.ONE;
        BigDecimal fee = request.instant() ? INSTANT_FEE : BigDecimal.ZERO;
        if (!from.currency().equals(to.currency())) {
            rate = rates.rate(from.currency(), to.currency()).orElse(null);
            if (rate == null) {
                return Result.fail("fx.unavailable", "No rate for " + from.currency() + "/" + to.currency() + ".");
            }

            BigDecimal foreignFee = request.amount().multiply(FOREIGN_FEE_RATE).setScale(2, RoundingMode.HALF_EVEN);
            fee = fee.add(foreignFee.max(MINIMUM_FOREIGN_FEE));
        }

        BigDecimal debit = request.amount().add(fee);
        if (debit.compareTo(from.available()) > 0) {
            return Result.fail("funds.insufficient", "Only " + Formats.plain(from.available()) + " is available.");
        }

        BigDecimal credit = request.amount().multiply(rate).setScale(Currencies.decimalPlaces(to.currency()), RoundingMode.HALF_EVEN);
        if (credit.signum() <= 0) {
            return Result.fail("amount.tooSmall", "The amount is nothing in " + to.currency() + ".");
        }

        from.debit(debit);
        to.credit(credit);
        post(from, request.amount(), EntryKind.TRANSFER_OUT, request.reference());
        if (fee.signum() > 0) {
            post(from, fee, EntryKind.FEE, "Transfer fee");
        }

        post(to, credit, EntryKind.TRANSFER_IN, request.reference());
        return Result.ok(new TransferReceipt(UUID.randomUUID(), debit, credit, fee, rate));
    }

    /** Runs the instant transfers first, then the smallest first. */
    public List<Result<TransferReceipt>> batch(List<TransferRequest> requests) {
        List<TransferRequest> ordered = new ArrayList<>(requests);
        ordered.sort(Comparator.comparing(TransferRequest::instant).reversed().thenComparing(TransferRequest::amount));
        List<Result<TransferReceipt>> results = new ArrayList<>();
        for (TransferRequest request : ordered) {
            results.add(transfer(request));
        }

        return results;
    }

    private void post(Account account, BigDecimal amount, EntryKind kind, String description) {
        ledger.post(new LedgerEntry(UUID.randomUUID(), account.id(), amount, account.currency(), kind, clock.now(), description));
    }
}
