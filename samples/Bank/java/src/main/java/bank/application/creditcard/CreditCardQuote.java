package bank.application.creditcard;

import bank.domain.ProductTier;
import java.math.BigDecimal;
import java.util.UUID;

/** An offer to a customer. */
public record CreditCardQuote(
    UUID customerId,
    BigDecimal amount,
    int termMonths,
    BigDecimal rate,
    BigDecimal monthlyAmount,
    ProductTier tier,
    boolean manualReview) {
}
