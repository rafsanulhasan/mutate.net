package bank.application.statements;

import bank.application.AccountRepository;
import bank.application.Ledger;
import bank.domain.BankError;
import bank.domain.EntryKind;
import bank.domain.Formats;
import bank.domain.LedgerEntry;
import bank.domain.Result;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.EnumMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;

/** Builds monthly statements from the ledger. */
public final class StatementService {
    private final AccountRepository accounts;
    private final Ledger ledger;

    public StatementService(AccountRepository accounts, Ledger ledger) {
        this.accounts = accounts;
        this.ledger = ledger;
    }

    /** Makes the statement of an account for a month, 1 to 12. */
    public Result<Statement> build(UUID accountId, int year, int month) {
        if (month < 1 || month > 12) {
            return Result.fail("month.invalid", "The month must be 1 to 12.");
        }

        if (accounts.get(accountId).isEmpty()) {
            return Result.fail(BankError.notFound("account"));
        }

        LocalDate first = LocalDate.of(year, month, 1);
        LocalDate next = first.plusMonths(1);
        BigDecimal opening = BigDecimal.ZERO;
        List<LedgerEntry> inMonth = new ArrayList<>();
        for (LedgerEntry entry : ledger.forAccount(accountId)) {
            LocalDate day = entry.bookedOn();
            if (day.isBefore(first)) {
                opening = opening.add(entry.signedAmount());
            }

            if (!day.isBefore(first) && day.isBefore(next)) {
                inMonth.add(entry);
            }
        }

        BigDecimal balance = opening;
        BigDecimal credits = BigDecimal.ZERO;
        BigDecimal debits = BigDecimal.ZERO;
        List<StatementLine> lines = new ArrayList<>();
        Map<EntryKind, BigDecimal> byKind = new EnumMap<>(EntryKind.class);
        for (LedgerEntry entry : inMonth) {
            balance = balance.add(entry.signedAmount());
            lines.add(new StatementLine(entry.bookedOn(), entry.description(), entry.signedAmount(), balance));
            if (entry.isCredit()) {
                credits = credits.add(entry.amount());
            } else {
                debits = debits.add(entry.amount());
            }

            byKind.merge(entry.kind(), entry.amount(), BigDecimal::add);
        }

        return Result.ok(new Statement(accountId, year, month, opening, balance, credits, debits, lines, byKind));
    }

    /** Writes a statement as text. */
    public static String render(Statement statement) {
        StringBuilder text = new StringBuilder();
        text.append(String.format(Locale.ROOT, "Statement %d-%02d\n", statement.year(), statement.month()));
        text.append("Opening balance ").append(Formats.grouped(statement.opening())).append('\n');
        for (StatementLine line : statement.lines()) {
            text.append(String.format(
                Locale.ROOT, "%s %-30s %,12.2f %,12.2f\n", line.date(), line.description(), line.amount(), line.balance()));
        }

        text.append("Closing balance ").append(Formats.grouped(statement.closing())).append('\n');
        return text.toString();
    }
}
