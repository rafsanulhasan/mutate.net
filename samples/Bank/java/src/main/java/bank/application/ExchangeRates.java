package bank.application;

import java.math.BigDecimal;
import java.util.Optional;

/** Quotes what one unit of a currency is worth in another. */
public interface ExchangeRates {
    Optional<BigDecimal> rate(String from, String to);
}
