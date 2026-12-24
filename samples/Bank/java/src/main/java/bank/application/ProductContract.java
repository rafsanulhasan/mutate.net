package bank.application;

import bank.domain.ProductTier;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;

/** A product held by a customer, kept by the product's own repository. */
public record ProductContract(
    UUID id,
    UUID customerId,
    UUID accountId,
    String product,
    BigDecimal amount,
    int termMonths,
    BigDecimal rate,
    ProductTier tier,
    LocalDate startsOn) {

    /** The first day after the term; a contract without a term does not end. */
    public LocalDate endsOn() {
        return termMonths == 0 ? LocalDate.MAX : startsOn.plusMonths(termMonths);
    }

    public boolean isActiveOn(LocalDate day) {
        return !day.isBefore(startsOn) && day.isBefore(endsOn());
    }
}
