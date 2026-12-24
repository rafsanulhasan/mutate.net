package bank.application.termdeposit;

import bank.application.AccountRepository;
import bank.application.Clock;
import bank.application.ContractRepository;
import bank.application.CustomerRepository;
import bank.application.Ledger;
import bank.application.MonthEndParticipant;
import bank.application.MonthEndResult;
import bank.application.NotificationSender;
import bank.application.ProductContract;
import bank.application.ProductRequest;
import bank.domain.Account;
import bank.domain.AccountStatus;
import bank.domain.BankError;
import bank.domain.Customer;
import bank.domain.EntryKind;
import bank.domain.Formats;
import bank.domain.LedgerEntry;
import bank.domain.ProductTier;
import bank.domain.Result;
import bank.domain.products.TermDepositPolicy;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;

/** Quotes, opens and services Term Deposit contracts. */
public final class TermDepositService implements MonthEndParticipant {
    public static final String PRODUCT_CODE = "TER11";

    private final CustomerRepository customers;
    private final AccountRepository accounts;
    private final Ledger ledger;
    private final ContractRepository contracts;
    private final NotificationSender notifications;
    private final Clock clock;
    private final TermDepositCalculator calculator = new TermDepositCalculator();
    private final TermDepositValidator validator = new TermDepositValidator();

    /** Makes the service over the repository of this product's contracts. */
    public TermDepositService(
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
    public Result<TermDepositQuote> quote(ProductRequest request) {
        List<BankError> errors = validator.validate(request);
        if (!errors.isEmpty()) {
            return Result.fail(errors);
        }

        Customer customer = customers.get(request.customerId()).orElse(null);
        if (customer == null) {
            return Result.fail(BankError.notFound("customer"));
        }

        if (!TermDepositPolicy.isEligible(customer, clock.today())) {
            return Result.fail("customer.notEligible", "The customer may not hold this product.");
        }

        ProductTier tier = TermDepositPolicy.tierFor(customer, request.amount());
        boolean review = TermDepositPolicy.needsManualReview(customer, request.amount());
        BigDecimal discount = TermDepositPolicy.tierDiscount(tier).divide(BigDecimal.valueOf(4));
        BigDecimal rate = calculator.annualRate(request.amount(), request.termMonths()).add(discount);
        BigDecimal monthly = calculator.monthlyInterest(request.amount(), request.termMonths());
        return Result.ok(new TermDepositQuote(customer.id(), request.amount(), request.termMonths(), rate, monthly, tier, review));
    }

    /** Quotes, then books the contract on a new account and tells the customer. */
    public Result<ProductContract> open(ProductRequest request) {
        Result<TermDepositQuote> quoted = quote(request);
        if (!quoted.isSuccess()) {
            return Result.fail(quoted.errors());
        }

        TermDepositQuote quote = quoted.value();
        if (quote.manualReview()) {
            return Result.fail("review.required", "The request needs a manual review.");
        }

        LocalDate today = clock.today();
        Account account = new Account(
            UUID.randomUUID(), request.customerId(), PRODUCT_CODE, request.currency(), today, BigDecimal.ZERO);
        accounts.add(account);
        post(account, request.amount(), EntryKind.DEPOSIT, "Opening deposit");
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

    /** Books the interest and fees of a month on every active contract with an open account. */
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
            int tenure = (monthEnd.getYear() - contract.startsOn().getYear()) * 12
                + monthEnd.getMonthValue() - contract.startsOn().getMonthValue();
            BigDecimal interest = calculator.monthlyInterest(account.balance(), tenure);
            int transactions = 0;
            for (LedgerEntry entry : ledger.forAccount(account.id())) {
                if (entry.kind() == EntryKind.WITHDRAWAL
                    || entry.kind() == EntryKind.TRANSFER_OUT
                    || entry.kind() == EntryKind.PAYMENT) {
                    transactions++;
                }
            }

            BigDecimal fee = calculator.fee(account.balance(), transactions);
            credited = credited.add(post(account, interest, EntryKind.INTEREST, "Monthly interest"));
            charged = charged.add(post(account, fee, EntryKind.FEE, "Monthly fee"));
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
