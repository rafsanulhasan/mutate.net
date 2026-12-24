package bank.application.personalloan;

import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.application.ProductRequest;
import bank.domain.BankError;
import java.math.BigDecimal;
import java.util.List;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class PersonalLoanValidatorTest {
    private static List<String> codes(ProductRequest request) {
        return new PersonalLoanValidator().validate(request).stream().map(BankError::code).toList();
    }

    @Test
    void aCompleteRequestIsValid() {
        assertEquals(List.of(), codes(new ProductRequest(UUID.randomUUID(), new BigDecimal("2000"), 36, "EUR")));
    }

    @ParameterizedTest
    @CsvSource({
        "0.00, 36, EUR, amount.positive",
        "75001.00, 36, EUR, amount.max",
        "100.00, 97, EUR, term.range",
        "100.00, 36, XYZ, currency.unsupported",
    })
    void aBrokenRuleIsReportedByCode(BigDecimal amount, int term, String currency, String code) {
        assertEquals(List.of(code), codes(new ProductRequest(UUID.randomUUID(), amount, term, currency)));
    }

    @Test
    void missingCustomerAndLongPurposeAreBothReported() {
        ProductRequest request = new ProductRequest(null, new BigDecimal("2000"), 36, "EUR", "x".repeat(201));
        assertEquals(List.of("customer.required", "purpose.length"), codes(request));
    }
}
