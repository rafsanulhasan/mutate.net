package bank.application.foreignexchange;

import bank.application.ProductRequest;
import bank.application.Validator;
import bank.domain.Currencies;
import java.math.BigDecimal;

/** Checks a request for the Foreign Exchange product. */
public final class ForeignExchangeValidator extends Validator<ProductRequest> {
    public static final BigDecimal MAX_AMOUNT = new BigDecimal("1000000");
    public static final int MIN_TERM = 0;
    public static final int MAX_TERM = 0;

    public ForeignExchangeValidator() {
        ruleFor(r -> r.customerId() != null, "customer.required", "A customer is required.");
        ruleFor(r -> r.amount().signum() > 0, "amount.positive", "The amount must be positive.");
        ruleFor(r -> r.amount().compareTo(MAX_AMOUNT) <= 0, "amount.max", "The amount may not exceed " + MAX_AMOUNT + ".");
        ruleFor(
            r -> r.termMonths() >= MIN_TERM && r.termMonths() <= MAX_TERM,
            "term.range",
            "The term must be " + MIN_TERM + " to " + MAX_TERM + " months.");
        ruleFor(r -> Currencies.isSupported(r.currency()), "currency.unsupported", "The currency is not supported.");
        ruleFor(r -> r.purpose().length() <= 200, "purpose.length", "The purpose is too long.");
    }
}
