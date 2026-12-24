package bank.domain;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;

class CustomerTest {
    private static Customer customer(String name, LocalDate born, Segment segment) {
        return new Customer(UUID.randomUUID(), name, born, "NL", RiskRating.LOW, segment, BigDecimal.ZERO);
    }

    @ParameterizedTest
    @CsvSource({"2000-06-15, 26", "2000-06-16, 25", "2008-06-15, 18", "2008-06-16, 17"})
    void ageCountsFullYears(LocalDate born, int age) {
        LocalDate today = LocalDate.of(2026, 6, 15);
        Customer customer = customer("A", born, Segment.RETAIL);
        assertEquals(age, customer.ageOn(today));
        assertEquals(age >= 18, customer.isAdultOn(today));
    }

    @Test
    void businessCustomersAreLabelled() {
        assertEquals("Acme (business)", customer("Acme", LocalDate.of(2000, 1, 1), Segment.BUSINESS).displayName());
    }

    @ParameterizedTest
    @CsvSource({"NL, ABNA, 417164300", "DE, DEUT, 123456789"})
    void ibanRoundTrip(String country, String bank, long number) {
        String iban = Iban.of(country, bank, number);
        assertTrue(iban.startsWith(country));
        assertTrue(Iban.isValid(iban));
        String wrong = iban.endsWith("0") ? "1" : "0";
        assertFalse(Iban.isValid(iban.substring(0, iban.length() - 1) + wrong));
    }

    @ParameterizedTest
    @ValueSource(strings = {"", "NL12", "NL91 ABNA 0417 1643 0!"})
    void invalidIbans(String iban) {
        assertFalse(Iban.isValid(iban));
    }

    @Test
    void resultsCarryErrors() {
        Result<Integer> failed = Result.fail(BankError.notFound("thing"));
        assertFalse(failed.isSuccess());
        assertTrue(failed.hasError("thing.notFound"));
        assertFalse(failed.hasError("other"));

        Result<Integer> done = Result.ok(2);
        assertTrue(done.isSuccess());
        assertEquals(2, done.value());
    }
}
