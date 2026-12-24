package bank.domain;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class MoneyTest {
    private static Money money(String amount, String currency) {
        return new Money(new BigDecimal(amount), currency);
    }

    private static Money eur(String amount) {
        return money(amount, "EUR");
    }

    @ParameterizedTest
    @CsvSource({"10.25, 4.75, 15", "-3, 3, 0", "0.1, 0.2, 0.3"})
    void adding(String a, String b, String sum) {
        assertEquals(eur(sum), eur(a).add(eur(b)));
    }

    @Test
    void currenciesDoNotMix() {
        Money usd = money("1", "USD");
        assertThrows(CurrencyMismatchException.class, () -> eur("1").add(usd));
        assertThrows(CurrencyMismatchException.class, () -> eur("1").moreThan(usd));
    }

    @Test
    void comparisons() {
        Money one = eur("1");
        Money two = eur("2");
        assertTrue(two.moreThan(one));
        assertTrue(one.lessThan(two));
        assertTrue(one.atMost(eur("1.00")));
        assertTrue(two.atLeast(one));
        assertFalse(one.atLeast(two));

        Money difference = one.subtract(two);
        assertEquals(eur("-1"), difference);
        assertTrue(difference.isNegative());
        assertEquals(one, difference.abs());
    }

    @ParameterizedTest
    @CsvSource({"2.345, EUR, 2.34", "2.355, EUR, 2.36", "123.5, JPY, 124"})
    void roundingFollowsTheCurrency(String amount, String currency, String expected) {
        assertEquals(money(expected, currency), money(amount, currency).round());
    }

    @Test
    void text() {
        assertEquals("1,234.50 EUR", eur("1234.5").toString());
    }

    @Test
    void currencyTable() {
        assertTrue(Currencies.isSupported("CHF"));
        assertFalse(Currencies.isSupported("XYZ"));
        assertEquals(0, Currencies.decimalPlaces("JPY"));
        assertEquals(2, Currencies.decimalPlaces("XYZ"));
        assertEquals(6, Currencies.all().size());
    }
}
