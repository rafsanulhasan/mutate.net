#include "application/statements.h"

#include <stdlib.h>
#include <string.h>

#include "bank_fixture.h"
#include "check.h"

TEST(statement_totals_the_month)
{
    Bank *bank = seeded_bank();
    Account *account = new_account(bank, new_customer(bank, default_registration()).id, "EUR", WHOLE(500), 0);
    Amount balance;
    Errors errors = {0};
    REQUIRE(accounts_withdraw(&bank->account_service, account->id, WHOLE(120), "groceries", &balance, &errors) == BANK_OK);
    REQUIRE(accounts_deposit(&bank->account_service, account->id, WHOLE(20), "refund", &balance, &errors) == BANK_OK);
    LedgerEntry earlier = {
        .id = id_new(),
        .account_id = account->id,
        .amount = WHOLE(100),
        .currency = "EUR",
        .kind = KIND_DEPOSIT,
        .booked_at = date_start(date_new(2026, 5, 15)),
        .description = "earlier",
    };
    ledger_post(bank->ledger, &earlier);

    Statement statement;
    REQUIRE(statements_build(&bank->statement_service, account->id, 2026, 6, &statement, &errors) == BANK_OK);
    CHECK_INT(statement.opening, WHOLE(100));
    CHECK_INT(statement.closing, WHOLE(500));
    CHECK_INT(statement.credits, WHOLE(520));
    CHECK_INT(statement.debits, WHOLE(120));
    CHECK_INT(statement.line_count, 3);
    CHECK_INT(statement.by_kind[KIND_DEPOSIT], WHOLE(520));

    char *text = statement_render(&statement);
    CHECK(strstr(text, "Statement 2026-06") != NULL);
    CHECK(strstr(text, "Closing balance 500.00") != NULL);
    free(text);
    statement_free(&statement);
    bank_free(bank);
}

TEST(statement_month_must_exist)
{
    static const int months[] = {0, 13};
    for (size_t i = 0; i < COUNT_OF(months); i++) {
        Bank *bank = seeded_bank();
        Statement statement;
        Errors errors = {0};
        CHECK_REFUSED(statements_build(&bank->statement_service, id_new(), 2026, months[i], &statement, &errors), errors, "month.invalid");
        bank_free(bank);
    }
}

TEST(statement_of_an_unknown_account_is_refused)
{
    Bank *bank = seeded_bank();
    Statement statement;
    Errors errors = {0};
    CHECK_REFUSED(statements_build(&bank->statement_service, id_new(), 2026, 6, &statement, &errors), errors, "account.notFound");
    bank_free(bank);
}
