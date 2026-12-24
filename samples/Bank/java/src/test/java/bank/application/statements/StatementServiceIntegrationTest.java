package bank.application.statements;

import static bank.Amounts.assertAmount;
import static bank.BankFixture.require;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.domain.Account;
import bank.domain.EntryKind;
import bank.domain.LedgerEntry;
import java.math.BigDecimal;
import java.time.Instant;
import java.util.UUID;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

@Tag("integration")
class StatementServiceIntegrationTest {
    private final BankFixture fixture = BankFixture.seeded();
    private final StatementService statements = fixture.bank().statements();

    @Test
    void aStatementTotalsTheMonth() {
        Account account = fixture.newAccount(fixture.newCustomer().id(), "EUR", "500", "0");
        require(fixture.bank().accounts().withdraw(account.id(), new BigDecimal("120"), "groceries"));
        require(fixture.bank().accounts().deposit(account.id(), new BigDecimal("20"), "refund"));
        Instant monthAgo = Instant.parse("2026-05-15T10:00:00Z");
        fixture.bank().ledger().post(new LedgerEntry(
            UUID.randomUUID(), account.id(), new BigDecimal("100"), "EUR", EntryKind.DEPOSIT, monthAgo, "earlier"));

        Statement statement = require(statements.build(account.id(), 2026, 6));
        assertAmount("100", statement.opening());
        assertAmount("500", statement.closing());
        assertAmount("520", statement.credits());
        assertAmount("120", statement.debits());
        assertEquals(3, statement.lines().size());
        assertAmount("520", statement.byKind().get(EntryKind.DEPOSIT));

        String text = StatementService.render(statement);
        assertTrue(text.contains("Statement 2026-06"));
        assertTrue(text.contains("Closing balance 500.00"));
    }

    @ParameterizedTest
    @ValueSource(ints = {0, 13})
    void theMonthMustExist(int month) {
        assertTrue(statements.build(UUID.randomUUID(), 2026, month).hasError("month.invalid"));
    }

    @Test
    void unknownAccountsHaveNoStatement() {
        assertTrue(statements.build(UUID.randomUUID(), 2026, 6).hasError("account.notFound"));
    }
}
