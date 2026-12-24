package bank.application.fraud;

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
class FraudServiceIntegrationTest {
    private static final BigDecimal AMOUNT = new BigDecimal("500.00");

    private static ProductRequest request(UUID customerId, BigDecimal amount) {
        return new ProductRequest(customerId, amount, 0, "EUR");
    }

    @Test
    void quoteForAnEligibleCustomerSucceeds() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer();
        FraudQuote quote = fixture.bank().fraud().quote(request(customer.id(), AMOUNT)).value();
        assertAmount("500.00", quote.amount());
        assertEquals(ProductTier.BRONZE, quote.tier());
        assertFalse(quote.manualReview());
        assertAmount("0.2500", quote.rate());
        assertAmount("0.00", quote.monthlyAmount());
    }

    @Test
    void quoteForAnUnknownCustomerFails() {
        assertTrue(BankFixture.seeded().bank().fraud().quote(request(UUID.randomUUID(), AMOUNT)).hasError("customer.notFound"));
    }

    @Test
    void quoteForACustomerOutsideTheMarketsIsRefused() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer("PT", Segment.RETAIL, "4000");
        assertTrue(fixture.bank().fraud().quote(request(customer.id(), AMOUNT)).hasError("customer.notEligible"));
    }

    @Test
    void anInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp() {
        Result<FraudQuote> result = BankFixture.seeded().bank().fraud().quote(request(UUID.randomUUID(), BigDecimal.ZERO));
        assertTrue(result.hasError("amount.positive"));
        assertFalse(result.hasError("customer.notFound"));
    }

    @Test
    void openBooksTheContractAndNotifies() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer();
        ProductContract contract = fixture.bank().fraud().open(request(customer.id(), AMOUNT)).value();
        assertEquals("FRA5", contract.product());
        assertEquals(LocalDate.of(2026, 6, 15), contract.startsOn());
        assertAmount("500.00", fixture.balance(contract.accountId()));
        assertTrue(fixture.bank().notifications().sent().stream()
            .anyMatch(n -> n.customerId().equals(customer.id()) && n.template().equals("FRA5.opened")));
        assertEquals(1, fixture.bank().contracts().get("FRA5").byCustomer(customer.id()).size());
    }

    @Test
    void monthEndBooksInterestAndFeesForOpenContracts() {
        BankFixture fixture = BankFixture.slow();
        Customer customer = fixture.newCustomer();
        assertTrue(fixture.bank().fraud().open(request(customer.id(), AMOUNT)).isSuccess());
        MonthEndResult result = fixture.bank().fraud().applyMonthEnd(LocalDate.of(2026, 6, 30));
        assertEquals(1, result.contracts());
        assertAmount("0.00", result.credited());
        assertAmount("0.00", result.charged());
    }
}
