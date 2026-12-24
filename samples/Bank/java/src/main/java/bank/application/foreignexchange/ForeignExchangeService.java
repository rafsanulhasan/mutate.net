package bank.application.foreignexchange;

import bank.application.AccountRepository;
import bank.application.Clock;
import bank.application.ContractRepository;
import bank.application.CustomerRepository;
import bank.application.Decision;
import bank.application.Ledger;
import bank.application.MonthEndParticipant;
import bank.application.MonthEndResult;
import bank.application.NotificationSender;
import bank.application.ProductContract;
import bank.application.ProductRequest;
import bank.application.RiskSignals;
import bank.domain.Account;
import bank.domain.AccountStatus;
import bank.domain.BankError;
import bank.domain.Customer;
import bank.domain.EntryKind;
import bank.domain.Formats;
import bank.domain.LedgerEntry;
import bank.domain.ProductTier;
import bank.domain.Result;
import bank.domain.products.ForeignExchangePolicy;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.time.temporal.ChronoUnit;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;

/** Quotes, opens and services Foreign Exchange contracts. */
public final class ForeignExchangeService implements MonthEndParticipant {
    public static final String PRODUCT_CODE = "FOR15";

    private static final String HOME_COUNTRY = "NL";

    private final CustomerRepository customers;
    private final AccountRepository accounts;
    private final Ledger ledger;
    private final ContractRepository contracts;
    private final NotificationSender notifications;
    private final Clock clock;
    private final ForeignExchangeCalculator calculator = new ForeignExchangeCalculator();
    private final ForeignExchangeValidator validator = new ForeignExchangeValidator();

    /** Makes the service over the repository of this product's contracts. */
    public ForeignExchangeService(
        CustomerRepository customers,
        AccountRepository accounts,
        Ledger ledger,
        ContractRepository contracts,
        NotificationSender notifications,
        Clock clock) {
        this.customers = customers;
        this.accounts = accounts;
        this.ledger = ledger;
        this.contracts = contracts;
        this.notifications = notifications;
        this.clock = clock;
    }

    @Override
    public String product() {
        return PRODUCT_CODE;
    }

    /** Works out an offer, without booking anything. */
    public Result<ForeignExchangeQuote> quote(ProductRequest request) {
        List<BankError> errors = validator.validate(request);
        if (!errors.isEmpty()) {
            return Result.fail(errors);
        }

        Customer customer = customers.get(request.customerId()).orElse(null);
        if (customer == null) {
            return Result.fail(BankError.notFound("customer"));
        }

        LocalDate today = clock.today();
        if (!ForeignExchangePolicy.isEligible(customer, today)) {
            return Result.fail("customer.notEligible", "The customer may not hold this product.");
        }

        ProductTier tier = ForeignExchangePolicy.tierFor(customer, request.amount());
        boolean review = ForeignExchangePolicy.needsManualReview(customer, request.amount());
        List<Account> held = accounts.byCustomer(customer.id());
        int ageDays = 0;
        for (Account account : held) {
            ageDays = Math.max(ageDays, (int) ChronoUnit.DAYS.between(account.openedOn(), today));
        }

        boolean international = !customer.country().equals(HOME_COUNTRY);
        int score = calculator.score(new RiskSignals(request.amount(), international, held.isEmpty(), 0, ageDays));
        Decision decision = calculator.decide(score);
        if (decision == Decision.BLOCK) {
            return Result.fail("risk.blocked", "Blocked with a score of " + score + ".");
        }

        BigDecimal rate = BigDecimal.valueOf(score, 2);
        BigDecimal fee = calculator.fee(request.amount(), international);
        boolean manualReview = review || decision == Decision.REVIEW;
        return Result.ok(new ForeignExchangeQuote(customer.id(), request.amount(), request.termMonths(), rate, fee, tier, manualReview));
    }

    /** Quotes, then books the contract on a new account and tells the customer. */
    public Result<ProductContract> open(ProductRequest request) {
        Result<ForeignExchangeQuote> quoted = quote(request);
        if (!quoted.isSuccess()) {
            return Result.fail(quoted.errors());
        }

        ForeignExchangeQuote quote = quoted.value();
        if (quote.manualReview()) {
            return Result.fail("review.required", "The request needs a manual review.");
        }

        LocalDate today = clock.today();
        Account account = new Account(
            UUID.randomUUID(), request.customerId(), PRODUCT_CODE, request.currency(), today, BigDecimal.ZERO);
        accounts.add(account);
        post(account, request.amount(), EntryKind.DEPOSIT, "Funding");
        post(account, quote.monthlyAmount(), EntryKind.FEE, "Set-up charge");
        ProductContract contract = new ProductContract(
            UUID.randomUUID(),
            request.customerId(),
            account.id(),
            PRODUCT_CODE,
            request.amount(),
            request.termMonths(),
            quote.rate(),
            quote.tier(),
            today);
        contracts.add(contract);
        notifications.send(request.customerId(), PRODUCT_CODE + ".opened", Map.of(
            "amount", Formats.plain(request.amount()),
            "rate", Formats.percent(quote.rate()),
            "tier", quote.tier().label()));
        return Result.ok(contract);
    }

    /** Adds up the active contracts. */
    public BigDecimal portfolio() {
        LocalDate today = clock.today();
        BigDecimal total = BigDecimal.ZERO;
        for (ProductContract contract : contracts.all()) {
            if (contract.isActiveOn(today)) {
                total = total.add(contract.amount());
            }
        }

        return total;
    }

    /** Counts the contracts by tier. */
    public Map<ProductTier, Integer> tierMix() {
        Map<ProductTier, Integer> mix = new EnumMap<>(ProductTier.class);
        for (ProductContract contract : contracts.all()) {
            mix.merge(contract.tier(), 1, Integer::sum);
        }

        return mix;
    }

    /** Charges the volume of a month on every active contract with an open account. */
    @Override
    public MonthEndResult applyMonthEnd(LocalDate monthEnd) {
        List<ProductContract> ordered = new ArrayList<>(contracts.all());
        ordered.sort(Comparator.comparing(ProductContract::startsOn));
        BigDecimal credited = BigDecimal.ZERO;
        BigDecimal charged = BigDecimal.ZERO;
        int count = 0;
        for (ProductContract contract : ordered) {
            if (!contract.isActiveOn(monthEnd)) {
                continue;
            }

            Account account = accounts.get(contract.accountId()).orElse(null);
            if (account == null || account.status() != AccountStatus.OPEN) {
                continue;
            }

            count++;
            BigDecimal volume = BigDecimal.ZERO;
            for (LedgerEntry entry : ledger.forAccount(account.id())) {
                if (!entry.isCredit() && entry.kind() != EntryKind.FEE) {
                    volume = volume.add(entry.amount());
                }
            }

            BigDecimal fee = calculator.fee(volume, false);
            if (volume.signum() > 0) {
                charged = charged.add(post(account, fee, EntryKind.FEE, "Monthly service charge"));
            }
        }

        return new MonthEndResult(PRODUCT_CODE, count, credited, charged);
    }

    /** Books an amount, a debit up to what is available, and returns what was booked. */
    private BigDecimal post(Account account, BigDecimal amount, EntryKind kind, String description) {
        boolean isCredit = kind == EntryKind.DEPOSIT || kind == EntryKind.INTEREST || kind == EntryKind.TRANSFER_IN;
        BigDecimal booked = isCredit ? amount : amount.min(account.available());
        if (booked.signum() <= 0) {
            return BigDecimal.ZERO;
        }

        if (isCredit) {
            account.credit(booked);
        } else {
            account.debit(booked);
        }

        ledger.post(new LedgerEntry(UUID.randomUUID(), account.id(), booked, account.currency(), kind, clock.now(), description));
        return booked;
    }
}
