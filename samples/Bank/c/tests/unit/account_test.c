#include "domain/account.h"

#include "check.h"

static Account new_account(Amount overdraft)
{
    return account_new(id_new(), id_new(), "CUR", "EUR", date_new(2026, 1, 1), overdraft);
}

TEST(account_credit_and_debit)
{
    Account account = new_account(WHOLE(100));
    REQUIRE(account_credit(&account, WHOLE(50)) == BANK_OK);
    REQUIRE(account_debit(&account, WHOLE(120)) == BANK_OK);
    CHECK_INT(account.balance, WHOLE(-70));
    CHECK_INT(account_available(&account), WHOLE(30));
    CHECK_INT(account_debit(&account, 3001), BANK_INSUFFICIENT_FUNDS);
    CHECK_INT(account_available(&account), WHOLE(30));
}

TEST(account_amounts_must_be_positive)
{
    static const Amount amounts[] = {0, WHOLE(-1)};
    for (size_t i = 0; i < COUNT_OF(amounts); i++) {
        Account account = new_account(0);
        CHECK_INT(account_credit(&account, amounts[i]), BANK_CREDIT_NOT_POSITIVE);
        CHECK_INT(account_debit(&account, amounts[i]), BANK_DEBIT_NOT_POSITIVE);
    }
}

TEST(account_frozen_and_closed)
{
    Account account = new_account(0);
    REQUIRE(account_freeze(&account) == BANK_OK);
    CHECK_INT(account_credit(&account, WHOLE(1)), BANK_ACCOUNT_NOT_OPEN);
    account_unfreeze(&account);
    REQUIRE(account_credit(&account, WHOLE(1)) == BANK_OK);
    CHECK_INT(account_close(&account), BANK_BALANCE_NOT_ZERO);
    REQUIRE(account_debit(&account, WHOLE(1)) == BANK_OK);
    REQUIRE(account_close(&account) == BANK_OK);
    CHECK_INT(account.status, ACCOUNT_CLOSED);
    CHECK_INT(account_freeze(&account), BANK_ACCOUNT_NOT_OPEN);
}

TEST(account_overdraft_changes)
{
    Account account = new_account(WHOLE(100));
    REQUIRE(account_debit(&account, WHOLE(80)) == BANK_OK);
    CHECK_INT(account_change_overdraft(&account, WHOLE(50)), BANK_BELOW_OVERDRAFT);
    CHECK_INT(account_change_overdraft(&account, WHOLE(-1)), BANK_NEGATIVE_OVERDRAFT);
    REQUIRE(account_change_overdraft(&account, WHOLE(80)) == BANK_OK);
    CHECK_INT(account_available(&account), 0);
}

TEST(ledger_entries_know_their_sign)
{
    LedgerEntry credit = {.id = id_new(), .account_id = id_new(), .amount = WHOLE(5), .currency = "EUR", .kind = KIND_INTEREST, .description = "i"};
    LedgerEntry debit = credit;
    debit.kind = KIND_FEE;
    CHECK_INT(ledger_entry_signed_amount(&credit), WHOLE(5));
    CHECK_INT(ledger_entry_signed_amount(&debit), WHOLE(-5));
}
