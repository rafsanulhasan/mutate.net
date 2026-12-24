package bank;

import static bank.ProductJourneyIntegrationTest.assertRefused;
import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.application.ProductContract;
import bank.application.ProductRequest;
import bank.domain.Customer;
import bank.domain.Result;
import bank.domain.Segment;
import java.math.BigDecimal;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

/** What the scoring products and the lenders refuse once they know the customer. */
@Tag("integration")
class RiskJourneyIntegrationTest {
    private final BankFixture fixture = BankFixture.empty();

    private Result<ProductContract> open(String code, Customer customer, String amount, int term) {
        ProductRequest request = new ProductRequest(customer.id(), new BigDecimal(amount), term, "EUR");
        return Product.of(code, fixture.bank()).open().apply(request);
    }

    @ParameterizedTest
    @CsvSource({"PAY8, 10001", "FRA5, 5001", "FOR15, 20001", "COM10, 15001"})
    void aLargeAmountFromANewCustomerAbroadIsBlocked(String code, String amount) {
        Customer customer = fixture.newCustomer("BE", Segment.RETAIL, "4000");
        assertRefused(open(code, customer, amount, 0), "risk.blocked: Blocked with a score of 80.");
    }

    @ParameterizedTest
    @CsvSource({"PAY8, 2501, true", "FRA5, 1001, true", "FOR15, 5001, false", "COM10, 3001, true"})
    void aMediumAmountFromANewCustomerIsReviewedUnlessTheProductAllowsMore(String code, String amount, boolean review) {
        assertEquals(review, open(code, fixture.newCustomer(), amount, 0).hasError("review.required"));
    }

    @ParameterizedTest
    @CsvSource({"MOR8, 60, 217.76", "PER12, 60, 234.23", "CAR7, 60, 229.21", "CRE10, 36, 415.40"})
    void aLoanMustFitTheIncome(String code, int term, String payment) {
        Customer customer = fixture.newCustomer("NL", Segment.RETAIL, "400");
        assertRefused(
            open(code, customer, "12000", term),
            "loan.unaffordable: A payment of " + payment + " is too high for the income.");
    }
}
