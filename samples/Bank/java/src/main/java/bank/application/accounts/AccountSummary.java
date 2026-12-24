package bank.application.accounts;

import bank.domain.AccountStatus;
import java.math.BigDecimal;
import java.util.UUID;

/** An account as its holder sees it. */
public record AccountSummary(
    UUID id, String product, String currency, BigDecimal balance, BigDecimal available, AccountStatus status) {
}
