package bank.domain.products;

import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.domain.Customer;
import bank.domain.ProductTier;
import bank.domain.RiskRating;
import bank.domain.Segment;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class PolicyTest {
    private static final LocalDate TODAY = LocalDate.of(2026, 6, 15);

    private static Customer person(int birthYear, String country, RiskRating risk, Segment segment) {
        return new Customer(
            UUID.randomUUID(), "P", LocalDate.of(birthYear, 1, 1), country, risk, segment, new BigDecimal("3000"));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void savingsEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, SavingsPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 10000.00, GOLD",
        "BUSINESS, 10000.00, SILVER",
        "RETAIL, 2500.00, SILVER",
        "RETAIL, 2499.00, BRONZE",
    })
    void savingsTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, SavingsPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2011, NL, LOW, false",
    })
    void checkingEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, CheckingPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 20000.00, GOLD",
        "BUSINESS, 20000.00, SILVER",
        "RETAIL, 5000.00, SILVER",
        "RETAIL, 4999.00, BRONZE",
    })
    void checkingTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, CheckingPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void termDepositEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, TermDepositPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 30000.00, GOLD",
        "BUSINESS, 30000.00, SILVER",
        "RETAIL, 7500.00, SILVER",
        "RETAIL, 7499.00, BRONZE",
    })
    void termDepositTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, TermDepositPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void rewardsEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, RewardsPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 40000.00, GOLD",
        "BUSINESS, 40000.00, SILVER",
        "RETAIL, 10000.00, SILVER",
        "RETAIL, 9999.00, BRONZE",
    })
    void rewardsTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, RewardsPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2006, NL, LOW, false",
    })
    void mortgageEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, MortgagePolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 10000.00, GOLD",
        "BUSINESS, 10000.00, SILVER",
        "RETAIL, 2500.00, SILVER",
        "RETAIL, 2499.00, BRONZE",
    })
    void mortgageTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, MortgagePolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void personalLoanEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, PersonalLoanPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 20000.00, GOLD",
        "BUSINESS, 20000.00, SILVER",
        "RETAIL, 5000.00, SILVER",
        "RETAIL, 4999.00, BRONZE",
    })
    void personalLoanTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, PersonalLoanPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void carLoanEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, CarLoanPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 30000.00, GOLD",
        "BUSINESS, 30000.00, SILVER",
        "RETAIL, 7500.00, SILVER",
        "RETAIL, 7499.00, BRONZE",
    })
    void carLoanTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, CarLoanPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void creditCardEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, CreditCardPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 40000.00, GOLD",
        "BUSINESS, 40000.00, SILVER",
        "RETAIL, 10000.00, SILVER",
        "RETAIL, 9999.00, BRONZE",
    })
    void creditCardTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, CreditCardPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2011, NL, LOW, false",
    })
    void paymentsEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, PaymentsPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 10000.00, GOLD",
        "BUSINESS, 10000.00, SILVER",
        "RETAIL, 2500.00, SILVER",
        "RETAIL, 2499.00, BRONZE",
    })
    void paymentsTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, PaymentsPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
    })
    void fraudEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, FraudPolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 20000.00, GOLD",
        "BUSINESS, 20000.00, SILVER",
        "RETAIL, 5000.00, SILVER",
        "RETAIL, 4999.00, BRONZE",
    })
    void fraudTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, FraudPolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
        "2009, NL, LOW, false",
    })
    void foreignExchangeEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, ForeignExchangePolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 30000.00, GOLD",
        "BUSINESS, 30000.00, SILVER",
        "RETAIL, 7500.00, SILVER",
        "RETAIL, 7499.00, BRONZE",
    })
    void foreignExchangeTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, ForeignExchangePolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }

    @ParameterizedTest
    @CsvSource({
        "1980, NL, LOW, true",
        "1980, PT, LOW, false",
        "1980, NL, PROHIBITED, false",
    })
    void complianceEligibility(int birthYear, String country, RiskRating risk, boolean expected) {
        assertEquals(expected, CompliancePolicy.isEligible(person(birthYear, country, risk, Segment.RETAIL), TODAY));
    }

    @ParameterizedTest
    @CsvSource({
        "PREMIER, 40000.00, GOLD",
        "BUSINESS, 40000.00, SILVER",
        "RETAIL, 10000.00, SILVER",
        "RETAIL, 9999.00, BRONZE",
    })
    void complianceTiers(Segment segment, BigDecimal amount, ProductTier expected) {
        assertEquals(expected, CompliancePolicy.tierFor(person(1980, "NL", RiskRating.LOW, segment), amount));
    }
}
