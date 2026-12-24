package bank.application.payments;

import bank.application.Decision;
import bank.application.RiskSignals;
import java.math.BigDecimal;
import java.math.RoundingMode;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;

/** Works out the risk score and charges of the Payments product. */
public final class PaymentsCalculator {
    public static final BigDecimal HIGH_AMOUNT = new BigDecimal("10000.00");
    public static final BigDecimal MEDIUM_AMOUNT = new BigDecimal("2500.00");
    public static final int REVIEW_AT = 40;
    public static final int BLOCK_AT = 70;
    public static final BigDecimal FEE_RATE = new BigDecimal("0.0015");
    public static final BigDecimal MINIMUM_FEE = new BigDecimal("0.50");
    public static final BigDecimal MAXIMUM_FEE = new BigDecimal("25.00");
    public static final BigDecimal INTERNATIONAL_SURCHARGE = new BigDecimal("2.50");

    /** Weighs the signals, from 0 to 100. */
    public int score(RiskSignals signals) {
        int score = 0;
        if (signals.amount().compareTo(HIGH_AMOUNT) > 0) {
            score += 30;
        } else if (signals.amount().compareTo(MEDIUM_AMOUNT) > 0) {
            score += 15;
        }

        if (signals.countryMismatch()) {
            score += 25;
        }

        if (signals.newDevice()) {
            score += 10;
        }

        score += Math.min(signals.recentAttempts() * 5, 20);
        if (signals.accountAgeDays() < 30) {
            score += 15;
        }

        return Math.min(Math.max(score, 0), 100);
    }

    /** Compares a score with the thresholds. */
    public Decision decide(int score) {
        if (score >= BLOCK_AT) {
            return Decision.BLOCK;
        }

        return score >= REVIEW_AT ? Decision.REVIEW : Decision.APPROVE;
    }

    /** The charge, with a floor, a surcharge across borders and a cap. */
    public BigDecimal fee(BigDecimal amount, boolean international) {
        BigDecimal fee = amount.multiply(FEE_RATE).setScale(2, RoundingMode.HALF_EVEN).max(MINIMUM_FEE);
        if (international) {
            fee = fee.add(INTERNATIONAL_SURCHARGE);
        }

        return fee.min(MAXIMUM_FEE);
    }

    /** Counts the decisions over a batch. */
    public Map<Decision, Integer> summarize(List<RiskSignals> batch) {
        Map<Decision, Integer> counts = new EnumMap<>(Decision.class);
        for (RiskSignals signals : batch) {
            counts.merge(decide(score(signals)), 1, Integer::sum);
        }

        return counts;
    }
}
