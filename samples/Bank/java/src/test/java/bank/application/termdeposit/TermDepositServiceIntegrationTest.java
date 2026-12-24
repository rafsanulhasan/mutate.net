package bank.application.termdeposit;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.application.MonthEndResult;
import bank.application.ProductContract;
import bank.application.ProductRequest;
import bank.domain.Customer;
import bank.domain.ProductTier;
import bank.domain.Result;
import bank.domain.Segment;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;

@Tag("integration")
class TermDepositServiceIntegrationTest {
    private static final BigDecimal AMOUNT = new BigDecimal("2000.00");

    private static ProductRequest request(UUID customerId, BigDecimal amount) {
        return new ProductRequest(customerId, amount, 12, "EUR");
    }

    @Test
    void quoteForAnEligibleCustomerSucceeds() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer();
        TermDepositQuote quote = fixture.bank().termDeposit().quote(request(customer.id(), AMOUNT)).value();
        assertAmount("2000.00", quote.amount());
        assertEquals(ProductTier.BRONZE, quote.tier());
        assertFalse(quote.manualReview());
        assertAmount("0.0250", quote.rate());
        assertAmount("4.17", quote.monthlyAmount());
    }

    @Test
    void quoteForAnUnknownCustomerFails() {
        assertTrue(BankFixture.seeded().bank().termDeposit().quote(request(UUID.randomUUID(), AMOUNT)).hasError("customer.notFound"));
    }

    @Test
    void quoteForACustomerOutsideTheMarketsIsRefused() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer("PT", Segment.RETAIL, "4000");
        assertTrue(fixture.bank().termDeposit().quote(request(customer.id(), AMOUNT)).hasError("customer.notEligible"));
    }

    @Test
    void anInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp() {
        Result<TermDepositQuote> result = BankFixture.seeded().bank().termDeposit().quote(request(UUID.randomUUID(), BigDecimal.ZERO));
        assertTrue(result.hasError("amount.positive"));
        assertFalse(result.hasError("customer.notFound"));
    }

    @Test
    void openBooksTheContractAndNotifies() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer();
        ProductContract contract = fixture.bank().termDeposit().open(request(customer.id(), AMOUNT)).value();
        assertEquals("TER11", contract.product());
        assertEquals(LocalDate.of(2026, 6, 15), contract.startsOn());
        assertAmount("2000.00", fixture.balance(contract.accountId()));
        assertTrue(fixture.bank().notifications().sent().stream()
            .anyMatch(n -> n.customerId().equals(customer.id()) && n.template().equals("TER11.opened")));
        assertEquals(1, fixture.bank().contracts().get("TER11").byCustomer(customer.id()).size());
    }

    @Test
    void monthEndBooksInterestAndFeesForOpenContracts() {
        BankFixture fixture = BankFixture.slow();
        Customer customer = fixture.newCustomer();
        assertTrue(fixture.bank().termDeposit().open(request(customer.id(), AMOUNT)).isSuccess());
        MonthEndResult result = fixture.bank().termDeposit().applyMonthEnd(LocalDate.of(2026, 6, 30));
        assertEquals(1, result.contracts());
        assertAmount("4.17", result.credited());
        assertAmount("0.00", result.charged());
    }
}
