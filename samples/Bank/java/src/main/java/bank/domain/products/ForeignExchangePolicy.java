package bank.domain.products;

import bank.domain.Customer;
import bank.domain.ProductTier;
import bank.domain.RiskRating;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.Set;

/** Tells who may hold a Foreign Exchange product, and on which terms. */
public final class ForeignExchangePolicy {
    public static final int MIN_AGE = 18;
    public static final int MAX_AGE = 120;

    private static final Set<String> COUNTRIES = Set.of("NL", "BE", "DE", "FR");
    private static final BigDecimal PREMIER_GOLD = new BigDecimal("30000");
    private static final BigDecimal BUSINESS_GOLD = new BigDecimal("60000");
    private static final BigDecimal RETAIL_SILVER = new BigDecimal("7500");
    private static final BigDecimal REVIEW_ABOVE = new BigDecimal("90000");

    private ForeignExchangePolicy() {
    }

    public static boolean isEligible(Customer customer, LocalDate today) {
        int age = customer.ageOn(today);
        if (age < MIN_AGE || age > MAX_AGE) {
            return false;
        }

        if (customer.risk() == RiskRating.PROHIBITED) {
            return false;
        }

        return COUNTRIES.contains(customer.country());
    }

    /** The tier the customer gets for an amount. */
    public static ProductTier tierFor(Customer customer, BigDecimal amount) {
        return switch (customer.segment()) {
            case PREMIER -> amount.compareTo(PREMIER_GOLD) >= 0 ? ProductTier.GOLD : ProductTier.SILVER;
            case BUSINESS -> amount.compareTo(BUSINESS_GOLD) >= 0 ? ProductTier.GOLD : ProductTier.SILVER;
            default -> amount.compareTo(RETAIL_SILVER) >= 0 ? ProductTier.SILVER : ProductTier.BRONZE;
        };
    }

    /** The advantage in rate of a tier. */
    public static BigDecimal tierDiscount(ProductTier tier) {
        return switch (tier) {
            case GOLD -> new BigDecimal("0.0100");
            case SILVER -> new BigDecimal("0.0050");
            default -> BigDecimal.ZERO;
        };
    }

    /** Whether someone has to look at the request. */
    public static boolean needsManualReview(Customer customer, BigDecimal amount) {
        return customer.risk() == RiskRating.HIGH
            || (customer.risk() == RiskRating.MEDIUM && amount.compareTo(REVIEW_ABOVE) > 0);
    }
}
