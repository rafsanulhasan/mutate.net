package bank.domain;

import static bank.Amounts.assertAmount;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;

import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.function.Executable;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;

class AccountTest {
    private static Account account(String overdraft) {
        LocalDate openedOn = LocalDate.of(2026, 1, 1);
        return new Account(UUID.randomUUID(), UUID.randomUUID(), "CUR", "EUR", openedOn, new BigDecimal(overdraft));
    }

    private static LedgerEntry entry(EntryKind kind, Instant bookedAt) {
        return new LedgerEntry(UUID.randomUUID(), UUID.randomUUID(), new BigDecimal("5"), "EUR", kind, bookedAt, "i");
    }

    private static void assertRefused(String message, Executable action) {
        assertEquals(message, assertThrows(DomainException.class, action).getMessage());
    }

    @Test
    void creditAndDebit() {
        Account account = account("100");
        account.credit(new BigDecimal("50"));
        account.debit(new BigDecimal("120"));
        assertAmount("-70", account.balance());
        assertAmount("30", account.available());

        InsufficientFundsException error =
            assertThrows(InsufficientFundsException.class, () -> account.debit(new BigDecimal("30.01")));
        assertAmount("30", error.available());
    }

    @ParameterizedTest
    @ValueSource(strings = {"0", "-1"})
    void amountsMustBePositive(BigDecimal amount) {
        Account account = account("0");
        assertRefused("A credit must be positive.", () -> account.credit(amount));
        assertRefused("A debit must be positive.", () -> account.debit(amount));
    }

    @Test
    void frozenAndClosedAccounts() {
        Account account = account("0");
        account.freeze();
        assertThrows(AccountNotOpenException.class, () -> account.credit(BigDecimal.ONE));
        account.unfreeze();
        account.credit(BigDecimal.ONE);
        assertRefused("Account " + account.id() + " still holds 1.00.", account::close);
        account.debit(BigDecimal.ONE);
        account.close();
        assertEquals(AccountStatus.CLOSED, account.status());
        assertThrows(AccountNotOpenException.class, account::freeze);
    }

    @Test
    void overdraftChanges() {
        Account account = account("100");
        account.debit(new BigDecimal("80"));
        assertRefused("The balance is below the new limit.", () -> account.changeOverdraft(new BigDecimal("50")));
        assertRefused("An overdraft limit cannot be negative.", () -> account.changeOverdraft(new BigDecimal("-1")));
        account.changeOverdraft(new BigDecimal("80"));
        assertAmount("0", account.available());
    }

    @Test
    void ledgerEntriesKnowTheirSign() {
        assertAmount("5", entry(EntryKind.INTEREST, Instant.EPOCH).signedAmount());
        assertAmount("-5", entry(EntryKind.FEE, Instant.EPOCH).signedAmount());
    }

    @ParameterizedTest
    @CsvSource({"2026-06-14T23:00:00Z, 2026-06-14", "1969-12-31T23:00:00Z, 1969-12-31"})
    void ledgerEntriesAreBookedOnTheirDayInUtc(Instant bookedAt, LocalDate expected) {
        assertEquals(expected, entry(EntryKind.DEPOSIT, bookedAt).bookedOn());
    }
}
