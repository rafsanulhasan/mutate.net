package bank.application.customers;

import static bank.BankFixture.require;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.domain.Account;
import bank.domain.Customer;
import bank.domain.RiskRating;
import bank.domain.Segment;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

@Tag("integration")
class CustomerServiceIntegrationTest {
    private final BankFixture fixture = BankFixture.seeded();
    private final CustomerService customers = fixture.bank().customers();

    private static RegisterCustomer registration(String name, String country, int birthYear) {
        return new RegisterCustomer(name, LocalDate.of(birthYear, 1, 1), country, Segment.RETAIL, new BigDecimal("1000"));
    }

    @ParameterizedTest
    @CsvSource({
        "NL, RETAIL, 4000, LOW",
        "NL, BUSINESS, 4000, MEDIUM",
        "PT, RETAIL, 4000, MEDIUM",
        "PT, BUSINESS, 0, HIGH",
        "DE, RETAIL, 60000, MEDIUM",
        "LU, PREMIER, 0, MEDIUM",
    })
    void initialRiskAddsUpPoints(String country, Segment segment, BigDecimal income, RiskRating expected) {
        assertEquals(
            expected,
            CustomerService.initialRisk(new RegisterCustomer("A", LocalDate.of(1980, 1, 1), country, segment, income)));
    }

    @ParameterizedTest
    @CsvSource({"'', NL, name.required", "Ann, nl, country.format", "Ann, XX, country.sanctioned"})
    void invalidRegistrationsAreRefused(String name, String country, String code) {
        assertTrue(customers.register(registration(name, country, 1990)).hasError(code));
    }

    @Test
    void aBirthDateInTheFutureIsRefused() {
        assertTrue(customers.register(registration("Ann", "NL", 2027)).hasError("dob.future"));
    }

    @Test
    void registrationTrimsTheNameAndStoresTheCustomer() {
        Customer customer = require(customers.register(registration("  Ann Smit ", "NL", 1990)));
        assertEquals("Ann Smit", customer.name());
        assertTrue(fixture.bank().customerRepository().get(customer.id()).isPresent());
    }

    @Test
    void riskReviewRaisesTheRatingOfDeeplyOverdrawnCustomers() {
        Customer customer = fixture.newCustomer("NL", Segment.RETAIL, "100");
        Account account = fixture.newAccount(customer.id(), "EUR", "0", "1000");
        require(fixture.bank().accounts().withdraw(account.id(), new BigDecimal("400"), "x"));
        assertEquals(RiskRating.MEDIUM, require(customers.reviewRisk(customer.id())).risk());
    }

    @Test
    void riskReviewLowersMediumCustomersInGoodStanding() {
        Customer customer = fixture.newCustomer("NL", Segment.BUSINESS, "4000");
        assertEquals(RiskRating.MEDIUM, customer.risk());
        require(fixture.bank().accounts().open(customer.id(), "CUR", "EUR", BigDecimal.ZERO));
        require(fixture.bank().accounts().open(customer.id(), "SAV", "EUR", BigDecimal.ZERO));
        assertEquals(RiskRating.LOW, require(customers.reviewRisk(customer.id())).risk());
        assertTrue(customers.reviewRisk(UUID.randomUUID()).hasError("customer.notFound"));
    }
}
