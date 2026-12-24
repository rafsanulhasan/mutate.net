package bank.application.accounts;

import static bank.Amounts.assertAmount;
import static bank.BankFixture.require;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.domain.Account;
import bank.domain.AccountStatus;
import bank.domain.Customer;
import bank.domain.RiskRating;
import bank.domain.Segment;
import java.math.BigDecimal;
import java.util.List;
import java.util.UUID;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

@Tag("integration")
class AccountServiceIntegrationTest {
    private final BankFixture fixture = BankFixture.seeded();
    private final AccountService accounts = fixture.bank().accounts();

    private Account open(String deposit, String overdraft) {
        return fixture.newAccount(fixture.newCustomer().id(), "EUR", deposit, overdraft);
    }

    @Test
    void openRefusesUnknownCustomersAndCurrencies() {
        Customer customer = fixture.newCustomer();
        assertTrue(accounts.open(UUID.randomUUID(), "CUR", "EUR", BigDecimal.ZERO).hasError("customer.notFound"));
        assertTrue(accounts.open(customer.id(), "CUR", "XYZ", BigDecimal.ZERO).hasError("currency.unsupported"));
    }

    @Test
    void highRiskCustomersGetNoOverdraft() {
        Customer customer = fixture.newCustomer("PT", Segment.BUSINESS, "0");
        assertEquals(RiskRating.HIGH, customer.risk());
        assertTrue(accounts.open(customer.id(), "CUR", "EUR", new BigDecimal("500")).hasError("overdraft.notAllowed"));
    }

    @Test
    void aCustomerHoldsAtMostTenOpenAccounts() {
        Customer customer = fixture.newCustomer();
        for (int i = 0; i < 10; i++) {
            require(accounts.open(customer.id(), "CUR", "EUR", BigDecimal.ZERO));
        }

        assertTrue(accounts.open(customer.id(), "CUR", "EUR", BigDecimal.ZERO).hasError("account.tooMany"));
    }

    @Test
    void depositAndWithdrawMoveTheBalance() {
        Account account = open("1000", "0");
        assertAmount("750", require(accounts.withdraw(account.id(), new BigDecimal("250"), "rent")));
        assertAmount("750", account.balance());
    }

    @ParameterizedTest
    @ValueSource(strings = {"0", "-5"})
    void amountsMustBePositive(BigDecimal amount) {
        Account account = open("0", "0");
        assertTrue(accounts.deposit(account.id(), amount, "x").hasError("amount.positive"));
        assertTrue(accounts.withdraw(account.id(), amount, "x").hasError("amount.positive"));
    }

    @Test
    void withdrawalsRespectTheDailyLimit() {
        Account account = open("9000", "0");
        require(accounts.withdraw(account.id(), new BigDecimal("3000"), "a"));
        require(accounts.withdraw(account.id(), new BigDecimal("2000"), "b"));
        assertTrue(accounts.withdraw(account.id(), new BigDecimal("0.01"), "c").hasError("limit.daily"));
    }

    @Test
    void withdrawalsCannotExceedBalanceAndOverdraft() {
        Account account = open("100", "50");
        assertTrue(accounts.withdraw(account.id(), new BigDecimal("150.01"), "x").hasError("funds.insufficient"));
        assertAmount("-50", require(accounts.withdraw(account.id(), new BigDecimal("150"), "x")));
    }

    @Test
    void frozenAccountsTakeNoBookings() {
        Account account = open("100", "0");
        account.freeze();
        assertTrue(accounts.deposit(account.id(), BigDecimal.ONE, "x").hasError("account.notOpen"));
        assertTrue(accounts.withdraw(account.id(), BigDecimal.ONE, "x").hasError("account.notOpen"));
        account.unfreeze();
        require(accounts.deposit(account.id(), BigDecimal.ONE, "x"));
    }

    @Test
    void onlyEmptyAccountsClose() {
        Account account = open("10", "0");
        assertTrue(accounts.close(account.id()).hasError("account.notEmpty"));
        require(accounts.withdraw(account.id(), BigDecimal.TEN, "x"));
        require(accounts.close(account.id()));
        assertEquals(AccountStatus.CLOSED, account.status());
        assertTrue(accounts.close(UUID.randomUUID()).hasError("account.notFound"));
    }

    @Test
    void summariesListOpenAccountsByProductThenBalance() {
        Customer customer = fixture.newCustomer();
        Account a = require(accounts.open(customer.id(), "SAV", "EUR", BigDecimal.ZERO));
        Account b = require(accounts.open(customer.id(), "CUR", "EUR", BigDecimal.ZERO));
        Account c = require(accounts.open(customer.id(), "CUR", "EUR", BigDecimal.ZERO));
        require(accounts.deposit(c.id(), new BigDecimal("50"), "x"));
        require(accounts.close(a.id()));

        assertEquals(List.of(c.id(), b.id()), accounts.summaries(customer.id()).stream().map(AccountSummary::id).toList());
    }
}
