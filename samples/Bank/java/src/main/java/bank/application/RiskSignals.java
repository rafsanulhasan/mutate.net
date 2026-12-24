package bank.application;

import java.math.BigDecimal;

/** The signals a scoring product weighs. */
public record RiskSignals(
    BigDecimal amount, boolean countryMismatch, boolean newDevice, int recentAttempts, int accountAgeDays) {
}
