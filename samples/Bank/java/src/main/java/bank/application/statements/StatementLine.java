package bank.application.statements;

import java.math.BigDecimal;
import java.time.LocalDate;

/** One booking on a statement, with the balance after it. */
public record StatementLine(LocalDate date, String description, BigDecimal amount, BigDecimal balance) {
}
