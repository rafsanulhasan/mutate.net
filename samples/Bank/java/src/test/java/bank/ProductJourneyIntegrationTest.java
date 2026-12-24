package bank;

import static bank.Amounts.assertAmount;
import static bank.BankFixture.require;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.application.MonthEndResult;
import bank.application.ProductContract;
import bank.application.ProductRequest;
import bank.domain.Account;
import bank.domain.Customer;
import bank.domain.Formats;
import bank.domain.ProductTier;
import bank.domain.Result;
import bank.domain.RiskRating;
import bank.domain.Segment;
import bank.infrastructure.Notification;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.FieldSource;

/**
 * Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
 * and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
 * the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.
 */
@Tag("integration")
class ProductJourneyIntegrationTest {
    private final BankFixture fixture = BankFixture.empty();

    private static int termOf(String code) {
        return switch (code) {
            case "TER11", "PER12", "CAR7", "CRE10" -> 36;
            case "MOR8" -> 66;
            default -> 0;
        };
    }

    private static ProductContract open(Product desk, Customer customer, String amount) {
        int term = termOf(desk.service().product());
        return require(desk.open().apply(new ProductRequest(customer.id(), new BigDecimal(amount), term, "EUR")));
    }

    /** Checks every error of a refused request, as "code: message". */
    static void assertRefused(Result<?> result, String... expected) {
        assertEquals(List.of(expected), result.errors().stream().map(e -> e.code() + ": " + e.message()).toList());
    }

    /** The bookings on the account of a contract, sorted by text. */
    private List<String> statement(ProductContract contract) {
        return fixture.bank().ledger().forAccount(contract.accountId()).stream()
            .map(e -> e.description() + " " + Formats.plain(e.signedAmount()))
            .sorted()
            .toList();
    }

    @ParameterizedTest
    @CsvSource({
        "SAV7, 1000000, 0, 0",
        "CHE8, 250000, 0, 0",
        "TER11, 2000000, 3, 120",
        "REW7, 100000, 0, 0",
        "MOR8, 1500000, 60, 360",
        "PER12, 75000, 6, 96",
        "CAR7, 120000, 12, 84",
        "CRE10, 25000, 1, 36",
        "PAY8, 500000, 0, 0",
        "FRA5, 10000000, 0, 0",
        "FOR15, 1000000, 0, 0",
        "COM10, 10000000, 0, 0",
    })
    void aRequestOverTheLimitsIsToldEveryReason(String code, BigDecimal maxAmount, int minTerm, int maxTerm) {
        Product desk = Product.of(code, fixture.bank());
        String termRange = "term.range: The term must be " + minTerm + " to " + maxTerm + " months.";
        BigDecimal tooMuch = maxAmount.add(new BigDecimal("0.01"));
        assertRefused(
            desk.open().apply(new ProductRequest(null, tooMuch, maxTerm + 1, "XYZ", "x".repeat(201))),
            "customer.required: A customer is required.",
            "amount.max: The amount may not exceed " + maxAmount + ".",
            termRange,
            "currency.unsupported: The currency is not supported.",
            "purpose.length: The purpose is too long.");

        assertRefused(
            desk.open().apply(new ProductRequest(UUID.randomUUID(), BigDecimal.ZERO, minTerm - 1, "EUR")),
            "amount.positive: The amount must be positive.",
            termRange);

        // The limits themselves are allowed; what is wrong here is only the customer.
        for (int term : List.of(minTerm, maxTerm)) {
            assertRefused(
                desk.open().apply(new ProductRequest(UUID.randomUUID(), maxAmount, term, "EUR", "x".repeat(200))),
                "customer.notFound: customer was not found.");
        }
    }

    @ParameterizedTest
    @FieldSource("bank.Bank#PRODUCT_CODES")
    void customersTheProductIsNotForAreToldWhy(String code) {
        Product desk = Product.of(code, fixture.bank());
        BigDecimal amount = new BigDecimal("1000");
        Customer abroad = fixture.newCustomer("PT", Segment.RETAIL, "4000");
        assertRefused(
            desk.open().apply(new ProductRequest(abroad.id(), amount, termOf(code), "EUR")),
            "customer.notEligible: The customer may not hold this product.");

        Customer highRisk = fixture.newCustomer("NL", Segment.BUSINESS, "60000");
        assertEquals(RiskRating.HIGH, highRisk.risk());
        assertRefused(
            desk.open().apply(new ProductRequest(highRisk.id(), amount, termOf(code), "EUR")),
            "review.required: The request needs a manual review.");
        assertAmount("0", desk.portfolio().get());
    }

    @ParameterizedTest
    @CsvSource(delimiter = ';', value = {
        "SAV7 ; 10,000.00 | 2.03 % | silver | open-ended | active",
        "CHE8 ; 10,000.00 | 0.28 % | silver | open-ended | active",
        "TER11 ; 10,000.00 | 3.13 % | silver | 3 years | active",
        "REW7 ; 10,000.00 | 0.98 % | silver | open-ended | active",
        "MOR8 ; 10,000.00 | 3.40 % | silver | 5 years 6 months | active",
        "PER12 ; 10,000.00 | 6.40 % | silver | 3 years | active",
        "CAR7 ; 10,000.00 | 5.00 % | silver | 3 years | active",
        "CRE10 ; 10,000.00 | 14.90 % | silver | 3 years | active",
    })
    void aContractIsShownAndAnnounced(String code, String expected) {
        Product desk = Product.of(code, fixture.bank());
        ProductContract contract = open(desk, fixture.newCustomer("NL", Segment.RETAIL, "9000"), "10000");
        String reference = code + "-" + contract.id().toString().substring(0, 8).toUpperCase(Locale.ROOT);
        assertEquals(List.of(reference + " | " + expected), desk.show().apply(List.of(contract), contract.startsOn()));

        List<Notification> sent = fixture.bank().notifications().sent();
        assertEquals(1, sent.size());
        String rate = expected.split(" \\| ")[1];
        assertEquals(Map.of("amount", "10000.00", "rate", rate, "tier", "Silver"), sent.get(0).values());
    }

    @ParameterizedTest
    @FieldSource("bank.Bank#PRODUCT_CODES")
    void thePortfolioAddsUpContractsAndTiers(String code) {
        Product desk = Product.of(code, fixture.bank());
        Customer retail = fixture.newCustomer("NL", Segment.RETAIL, "9000");
        Customer premier = fixture.newCustomer("NL", Segment.PREMIER, "9000");
        ProductContract small = open(desk, retail, "600");
        ProductContract other = open(desk, retail, "700");
        ProductContract silver = open(desk, premier, "800");
        assertAmount("2100", desk.portfolio().get());
        assertEquals(Map.of(ProductTier.BRONZE, 2, ProductTier.SILVER, 1), desk.tierMix().get());

        List<String> lines = desk.show().apply(List.of(small, silver, other), small.startsOn());
        assertEquals(List.of("800.00", "700.00", "600.00"), lines.stream().map(l -> l.split(" \\| ")[1]).toList());
        assertTrue(desk.show().apply(List.of(small), small.startsOn().minusDays(1)).get(0).endsWith("pending"));
    }

    @ParameterizedTest
    @FieldSource("bank.Bank#PRODUCT_CODES")
    void monthEndPassesOverFrozenAccounts(String code) {
        Product desk = Product.of(code, fixture.bank());
        Customer customer = fixture.newCustomer("NL", Segment.RETAIL, "9000");
        ProductContract frozen = open(desk, customer, "1000");
        ProductContract open = open(desk, customer, "1000");
        fixture.bank().accountRepository().get(frozen.accountId()).ifPresent(Account::freeze);
        List<String> before = statement(frozen);

        MonthEndResult result = desk.service().applyMonthEnd(LocalDate.of(2026, 6, 30));
        assertEquals(code, result.product());
        assertEquals(1, result.contracts());
        assertEquals(before, statement(frozen));
        assertEquals(0, fixture.balance(open.accountId()).compareTo(fixture.booked(open.accountId())));
    }

    @ParameterizedTest
    @CsvSource(delimiter = ';', value = {
        "SAV7 ; Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00 ; 0.75/4.00, 0.87/4.00",
        "CHE8 ; Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00 ; 0.05/0.00, 0.18/0.00",
        "TER11 ; Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00 ; 1.25/5.00, 1.37/5.00",
        "REW7 ; Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00 ; 0.25/0.00, 0.38/0.00",
        "MOR8 ; Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25 ; 16.86/3.25, 16.86/3.21",
        "PER12 ; Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75 ; 30.83/5.75, 30.83/5.61",
        "CAR7 ; Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58 ; 30.20/4.58, 30.20/4.47",
        "CRE10 ; Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83 ; 34.86/12.83, 34.86/12.55",
        "PAY8 ; Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50 ; 0.00/0.60, 0.00/0.60",
        "FRA5 ; Cash -400.00, Funding 1000.00 ; 0.00/0.00, 0.00/0.00",
        "FOR15 ; Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00 ; 0.00/1.60, 0.00/1.60",
        "COM10 ; Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00 ; 0.00/0.40, 0.00/0.40",
    })
    void theLedgerTellsTheWholeStory(String code, String bookings, String expectedTotals) {
        Product desk = Product.of(code, fixture.bank());
        ProductContract contract = open(desk, fixture.newCustomer("NL", Segment.RETAIL, "9000"), "1000");

        // A loan account has nothing to withdraw, so this is refused there.
        fixture.bank().accounts().withdraw(contract.accountId(), new BigDecimal("400"), "Cash");

        List<String> totals = new ArrayList<>();
        for (LocalDate monthEnd : List.of(LocalDate.of(2026, 6, 30), LocalDate.of(2028, 7, 31))) {
            MonthEndResult result = desk.service().applyMonthEnd(monthEnd);
            totals.add(Formats.plain(result.credited()) + "/" + Formats.plain(result.charged()));
        }

        assertEquals(bookings, String.join(", ", statement(contract)));
        assertEquals(expectedTotals, String.join(", ", totals));
    }
}
