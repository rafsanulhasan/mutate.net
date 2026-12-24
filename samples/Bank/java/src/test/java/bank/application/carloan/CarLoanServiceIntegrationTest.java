package bank.application.carloan;

import static bank.Amounts.assertAmount;
import static bank.Amounts.assertBetween;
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
class CarLoanServiceIntegrationTest {
    private static final BigDecimal AMOUNT = new BigDecimal("2000.00");

    private static ProductRequest request(UUID customerId, BigDecimal amount) {
        return new ProductRequest(customerId, amount, 36, "EUR");
    }

    @Test
    void quoteForAnEligibleCustomerSucceeds() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer();
        CarLoanQuote quote = fixture.bank().carLoan().quote(request(customer.id(), AMOUNT)).value();
        assertAmount("2000.00", quote.amount());
        assertEquals(ProductTier.BRONZE, quote.tier());
        assertFalse(quote.manualReview());
        assertAmount("0.0550", quote.rate());
        assertBetween(new BigDecimal("60.37"), new BigDecimal("60.41"), quote.monthlyAmount());
    }

    @Test
    void quoteForAnUnknownCustomerFails() {
        assertTrue(BankFixture.seeded().bank().carLoan().quote(request(UUID.randomUUID(), AMOUNT)).hasError("customer.notFound"));
    }

    @Test
    void quoteForACustomerOutsideTheMarketsIsRefused() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer("PT", Segment.RETAIL, "4000");
        assertTrue(fixture.bank().carLoan().quote(request(customer.id(), AMOUNT)).hasError("customer.notEligible"));
    }

    @Test
    void anInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp() {
        Result<CarLoanQuote> result = BankFixture.seeded().bank().carLoan().quote(request(UUID.randomUUID(), BigDecimal.ZERO));
        assertTrue(result.hasError("amount.positive"));
        assertFalse(result.hasError("customer.notFound"));
    }

    @Test
    void openBooksTheContractAndNotifies() {
        BankFixture fixture = BankFixture.seeded();
        Customer customer = fixture.newCustomer();
        ProductContract contract = fixture.bank().carLoan().open(request(customer.id(), AMOUNT)).value();
        assertEquals("CAR7", contract.product());
        assertEquals(LocalDate.of(2026, 6, 15), contract.startsOn());
        assertAmount("-2000.00", fixture.balance(contract.accountId()));
        assertTrue(fixture.bank().notifications().sent().stream()
            .anyMatch(n -> n.customerId().equals(customer.id()) && n.template().equals("CAR7.opened")));
        assertEquals(1, fixture.bank().contracts().get("CAR7").byCustomer(customer.id()).size());
    }

    @Test
    void monthEndBooksInterestAndFeesForOpenContracts() {
        BankFixture fixture = BankFixture.slow();
        Customer customer = fixture.newCustomer();
        assertTrue(fixture.bank().carLoan().open(request(customer.id(), AMOUNT)).isSuccess());
        MonthEndResult result = fixture.bank().carLoan().applyMonthEnd(LocalDate.of(2026, 6, 30));
        assertEquals(1, result.contracts());
        assertBetween(new BigDecimal("60.37"), new BigDecimal("60.41"), result.credited());
        assertTrue(result.charged().signum() > 0);
    }
}
