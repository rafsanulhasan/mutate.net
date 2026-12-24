package bank.domain;

import java.math.BigDecimal;
import java.math.RoundingMode;

/** An amount in one currency. The amount is kept without trailing zeros, so that 1.0 and 1.00 are equal. */
public record Money(BigDecimal amount, String currency) {
    public Money {
        amount = amount.stripTrailingZeros();
    }

    public static Money zero(String currency) {
        return new Money(BigDecimal.ZERO, currency);
    }

    public boolean isZero() {
        return amount.signum() == 0;
    }

    public boolean isNegative() {
        return amount.signum() < 0;
    }

    public Money add(Money other) {
        ensureSameCurrency(other);
        return new Money(amount.add(other.amount), currency);
    }

    public Money subtract(Money other) {
        ensureSameCurrency(other);
        return new Money(amount.subtract(other.amount), currency);
    }

    public boolean moreThan(Money other) {
        ensureSameCurrency(other);
        return amount.compareTo(other.amount) > 0;
    }

    public boolean lessThan(Money other) {
        ensureSameCurrency(other);
        return amount.compareTo(other.amount) < 0;
    }

    public boolean atLeast(Money other) {
        return !lessThan(other);
    }

    public boolean atMost(Money other) {
        return !moreThan(other);
    }

    public Money multiply(BigDecimal factor) {
        return new Money(amount.multiply(factor), currency);
    }

    /** Rounds half to even, to the places of the currency. */
    public Money round() {
        return new Money(amount.setScale(Currencies.decimalPlaces(currency), RoundingMode.HALF_EVEN), currency);
    }

    public Money negate() {
        return new Money(amount.negate(), currency);
    }

    public Money abs() {
        return isNegative() ? negate() : this;
    }

    /** Writes "1,234.50 EUR". */
    @Override
    public String toString() {
        return Formats.grouped(amount, Currencies.decimalPlaces(currency)) + " " + currency;
    }

    private void ensureSameCurrency(Money other) {
        if (!currency.equals(other.currency)) {
            throw new CurrencyMismatchException(currency, other.currency);
        }
    }
}
