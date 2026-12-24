package bank.infrastructure;

import bank.application.ExchangeRates;
import java.math.BigDecimal;
import java.math.RoundingMode;
import java.util.Map;
import java.util.Optional;

/** Quotes from a fixed table. */
public final class StaticExchangeRates implements ExchangeRates {
    private static final int RATE_PLACES = 6;

    /** What one unit of a currency is worth in euro. */
    private static final Map<String, BigDecimal> TO_EURO = Map.of(
        "USD", new BigDecimal("0.92"),
        "GBP", new BigDecimal("1.17"),
        "CHF", new BigDecimal("1.05"),
        "SEK", new BigDecimal("0.087"),
        "JPY", new BigDecimal("0.0061"));

    /** Quotes a rate to 6 decimals; empty without one. */
    @Override
    public Optional<BigDecimal> rate(String from, String to) {
        if (from.equals(to)) {
            return Optional.of(BigDecimal.ONE);
        }

        BigDecimal fromRate = TO_EURO.get(from);
        BigDecimal toRate = TO_EURO.get(to);
        if (to.equals("EUR") && fromRate != null) {
            return Optional.of(fromRate);
        }

        if (from.equals("EUR") && toRate != null) {
            return Optional.of(BigDecimal.ONE.divide(toRate, RATE_PLACES, RoundingMode.HALF_EVEN));
        }

        if (fromRate != null && toRate != null) {
            return Optional.of(fromRate.divide(toRate, RATE_PLACES, RoundingMode.HALF_EVEN));
        }

        return Optional.empty();
    }
}
