package bank.application.mortgage;

import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.application.ProductRequest;
import bank.domain.BankError;
import java.math.BigDecimal;
import java.util.List;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class MortgageValidatorTest {
    private static List<String> codes(ProductRequest request) {
        return new MortgageValidator().validate(request).stream().map(BankError::code).toList();
    }

    @Test
    void aCompleteRequestIsValid() {
        assertEquals(List.of(), codes(new ProductRequest(UUID.randomUUID(), new BigDecimal("2000"), 60, "EUR")));
    }

    @ParameterizedTest
    @CsvSource({
        "0.00, 60, EUR, amount.positive",
        "1500001.00, 60, EUR, amount.max",
        "100.00, 361, EUR, term.range",
        "100.00, 60, XYZ, currency.unsupported",
    })
    void aBrokenRuleIsReportedByCode(BigDecimal amount, int term, String currency, String code) {
        assertEquals(List.of(code), codes(new ProductRequest(UUID.randomUUID(), amount, term, currency)));
    }

    @Test
    void missingCustomerAndLongPurposeAreBothReported() {
        ProductRequest request = new ProductRequest(null, new BigDecimal("2000"), 60, "EUR", "x".repeat(201));
        assertEquals(List.of("customer.required", "purpose.length"), codes(request));
    }
}
