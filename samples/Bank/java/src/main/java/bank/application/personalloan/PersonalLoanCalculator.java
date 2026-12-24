package bank.application.personalloan;

import bank.domain.RiskRating;
import java.math.BigDecimal;
import java.math.MathContext;
import java.math.RoundingMode;
import java.util.ArrayList;
import java.util.List;

/** Works out the pricing and affordability of the Personal Loan product. */
public final class PersonalLoanCalculator {
    public static final BigDecimal BASE_APR = new BigDecimal("0.0690");
    public static final BigDecimal MIN_APR = new BigDecimal("0.0450");
    public static final BigDecimal MAX_APR = new BigDecimal("0.1600");
    public static final int LONG_TERM_MONTHS = 60;
    public static final BigDecimal MAX_DEBT_RATIO = new BigDecimal("0.2500");

    private static final BigDecimal MONTHS_PER_YEAR = BigDecimal.valueOf(12);

    /** Adds margins for the risk and a long term, within bounds. */
    public BigDecimal apr(RiskRating risk, int months) {
        BigDecimal margin = switch (risk) {
            case LOW -> BigDecimal.ZERO;
            case MEDIUM -> new BigDecimal("0.0150");
            case HIGH -> new BigDecimal("0.0400");
            default -> new BigDecimal("0.0800");
        };
        BigDecimal apr = BASE_APR.add(margin);
        if (months > LONG_TERM_MONTHS) {
            apr = apr.add(new BigDecimal("0.0050"));
        }

        return apr.max(MIN_APR).min(MAX_APR);
    }

    /** The level payment that pays off the principal, rounded to cents. */
    public BigDecimal monthlyPayment(BigDecimal principal, int months, BigDecimal annualRate) {
        if (principal.signum() <= 0 || months <= 0) {
            return BigDecimal.ZERO;
        }

        if (annualRate.signum() == 0) {
            return principal.divide(BigDecimal.valueOf(months), 2, RoundingMode.HALF_EVEN);
        }

        BigDecimal r = annualRate.divide(MONTHS_PER_YEAR, MathContext.DECIMAL128);
        BigDecimal factor = BigDecimal.ONE;
        for (int i = 0; i < months; i++) {
            factor = factor.multiply(BigDecimal.ONE.add(r), MathContext.DECIMAL128);
        }

        return principal.multiply(r).multiply(factor).divide(factor.subtract(BigDecimal.ONE), 2, RoundingMode.HALF_EVEN);
    }

    /** What the loan costs over its term. */
    public BigDecimal totalInterest(BigDecimal principal, int months, BigDecimal annualRate) {
        return monthlyPayment(principal, months, annualRate).multiply(BigDecimal.valueOf(months)).subtract(principal);
    }

    /** Compares the payment with the income. */
    public boolean isAffordable(BigDecimal payment, BigDecimal monthlyIncome) {
        return monthlyIncome.signum() > 0 && payment.compareTo(monthlyIncome.multiply(MAX_DEBT_RATIO)) <= 0;
    }

    /** Splits each payment in interest and principal; the last one pays off what remains. */
    public List<AmortizationLine> schedule(BigDecimal principal, int months, BigDecimal annualRate) {
        List<AmortizationLine> lines = new ArrayList<>();
        BigDecimal payment = monthlyPayment(principal, months, annualRate);
        BigDecimal remaining = principal;
        for (int month = 1; month <= months; month++) {
            BigDecimal interest = remaining.multiply(annualRate).divide(MONTHS_PER_YEAR, 2, RoundingMode.HALF_EVEN);
            BigDecimal part = month == months ? remaining : payment.subtract(interest);
            remaining = remaining.subtract(part);
            lines.add(new AmortizationLine(month, part.add(interest), interest, part, remaining));
        }

        return lines;
    }
}
