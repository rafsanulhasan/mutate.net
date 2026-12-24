package bank.application.statements;

import bank.domain.EntryKind;
import java.math.BigDecimal;
import java.util.List;
import java.util.Map;
import java.util.UUID;

/** One month of an account. */
public record Statement(
    UUID accountId,
    int year,
    int month,
    BigDecimal opening,
    BigDecimal closing,
    BigDecimal credits,
    BigDecimal debits,
    List<StatementLine> lines,
    Map<EntryKind, BigDecimal> byKind) {
}
