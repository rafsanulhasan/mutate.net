package bank.domain;

import static org.junit.jupiter.api.Assertions.assertEquals;

import java.math.BigDecimal;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class FormatsTest {
    @ParameterizedTest
    @CsvSource(delimiter = '|', value = {
        "0          | 0.00       | 0.00",
        "0.05       | 0.05       | 0.05",
        "-0.05      | -0.05      | -0.05",
        "999.99     | 999.99     | 999.99",
        "1000       | 1000.00    | 1,000.00",
        "-100000    | -100000.00 | -100,000.00",
        "1234567.89 | 1234567.89 | 1,234,567.89",
    })
    void amountsAsText(BigDecimal amount, String plain, String grouped) {
        assertEquals(plain, Formats.plain(amount));
        assertEquals(grouped, Formats.grouped(amount));
    }

    @ParameterizedTest
    @CsvSource({"0.0425, 4.25 %", "0.01625, 1.63 %", "0.02025, 2.03 %", "-0.01625, -1.63 %", "1, 100.00 %"})
    void ratesAsPercentRoundHalfAwayFromZero(BigDecimal rate, String expected) {
        assertEquals(expected, Formats.percent(rate));
    }
}
