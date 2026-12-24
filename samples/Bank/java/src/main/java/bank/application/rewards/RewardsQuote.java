package bank.application.rewards;

import bank.domain.ProductTier;
import java.math.BigDecimal;
import java.util.UUID;

/** An offer to a customer. */
public record RewardsQuote(
    UUID customerId,
    BigDecimal amount,
    int termMonths,
    BigDecimal rate,
    BigDecimal monthlyAmount,
    ProductTier tier,
    boolean manualReview) {
}
