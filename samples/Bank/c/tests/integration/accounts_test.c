#include "application/accounts.h"

#include <stdlib.h>

#include "bank_fixture.h"
#include "check.h"

// A bank with one more account, and calls on it with fewer arguments.
typedef struct {
    Bank *bank;
    Account *account;
    Amount balance;
    Errors errors;
} Desk;

static Desk open_desk(Amount deposit, Amount overdraft)
{
    Bank *bank = seeded_bank();
    return (Desk){.bank = bank, .account = new_account(bank, new_customer(bank, default_registration()).id, "EUR", deposit, overdraft)};
}

static Status deposit(Desk *desk, Amount amount)
{
    return accounts_deposit(&desk->bank->account_service, desk->account->id, amount, "x", &desk->balance, &desk->errors);
}

static Status withdraw(Desk *desk, Amount amount)
{
    return accounts_withdraw(&desk->bank->account_service, desk->account->id, amount, "x", &desk->balance, &desk->errors);
}

TEST(accounts_open_refuses_unknown_customers_and_currencies)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, default_registration());
    Account *account;
    Errors errors = {0};
    CHECK_REFUSED(accounts_open(&bank->account_service, id_new(), "CUR", "EUR", 0, &account, &errors), errors, "customer.notFound");
    CHECK_REFUSED(accounts_open(&bank->account_service, customer.id, "CUR", "XYZ", 0, &account, &errors), errors, "currency.unsupported");
    bank_free(bank);
}

TEST(accounts_high_risk_customers_get_no_overdraft)
{
    Bank *bank = seeded_bank();
    RegisterCustomer registration = default_registration();
    registration.country = "PT";
    registration.segment = SEGMENT_BUSINESS;
    registration.monthly_income = 0;
    Customer customer = new_customer(bank, registration);
    CHECK_INT(customer.risk, RISK_HIGH);

    Account *account;
    Errors errors = {0};
    CHECK_REFUSED(accounts_open(&bank->account_service, customer.id, "CUR", "EUR", WHOLE(500), &account, &errors), errors, "overdraft.notAllowed");
    bank_free(bank);
}

TEST(accounts_a_customer_holds_at_most_ten_open_accounts)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, default_registration());
    Account *account;
    Errors errors = {0};
    for (int i = 0; i < 10; i++) {
        REQUIRE(accounts_open(&bank->account_service, customer.id, "CUR", "EUR", 0, &account, &errors) == BANK_OK);
    }

    CHECK_REFUSED(accounts_open(&bank->account_service, customer.id, "CUR", "EUR", 0, &account, &errors), errors, "account.tooMany");
    bank_free(bank);
}

TEST(accounts_deposit_and_withdraw_move_the_balance)
{
    Desk desk = open_desk(WHOLE(1000), 0);
    REQUIRE(withdraw(&desk, WHOLE(250)) == BANK_OK);
    CHECK_INT(desk.balance, WHOLE(750));
    CHECK_INT(desk.account->balance, WHOLE(750));
    bank_free(desk.bank);
}

TEST(accounts_booked_amounts_must_be_positive)
{
    static const Amount amounts[] = {0, WHOLE(-5)};
    for (size_t i = 0; i < COUNT_OF(amounts); i++) {
        Desk desk = open_desk(0, 0);
        CHECK_REFUSED(deposit(&desk, amounts[i]), desk.errors, "amount.positive");
        CHECK_REFUSED(withdraw(&desk, amounts[i]), desk.errors, "amount.positive");
        bank_free(desk.bank);
    }
}

TEST(accounts_withdrawals_respect_the_daily_limit)
{
    Desk desk = open_desk(WHOLE(9000), 0);
    REQUIRE(withdraw(&desk, WHOLE(3000)) == BANK_OK);
    REQUIRE(withdraw(&desk, WHOLE(2000)) == BANK_OK);
    CHECK_REFUSED(withdraw(&desk, 1), desk.errors, "limit.daily");
    bank_free(desk.bank);
}

TEST(accounts_withdrawals_cannot_exceed_balance_and_overdraft)
{
    Desk desk = open_desk(WHOLE(100), WHOLE(50));
    CHECK_REFUSED(withdraw(&desk, 15001), desk.errors, "funds.insufficient");
    REQUIRE(withdraw(&desk, WHOLE(150)) == BANK_OK);
    CHECK_INT(desk.balance, WHOLE(-50));
    bank_free(desk.bank);
}

TEST(accounts_frozen_accounts_take_no_bookings)
{
    Desk desk = open_desk(WHOLE(100), 0);
    REQUIRE(account_freeze(desk.account) == BANK_OK);
    CHECK_REFUSED(deposit(&desk, WHOLE(1)), desk.errors, "account.notOpen");
    CHECK_REFUSED(withdraw(&desk, WHOLE(1)), desk.errors, "account.notOpen");
    account_unfreeze(desk.account);
    CHECK(deposit(&desk, WHOLE(1)) == BANK_OK);
    bank_free(desk.bank);
}

TEST(accounts_only_empty_accounts_close)
{
    Desk desk = open_desk(WHOLE(10), 0);
    const AccountService *service = &desk.bank->account_service;
    CHECK_REFUSED(accounts_close(service, desk.account->id, &desk.errors), desk.errors, "account.notEmpty");
    REQUIRE(withdraw(&desk, WHOLE(10)) == BANK_OK);
    REQUIRE(accounts_close(service, desk.account->id, &desk.errors) == BANK_OK);
    CHECK_INT(desk.account->status, ACCOUNT_CLOSED);
    CHECK_REFUSED(accounts_close(service, id_new(), &desk.errors), desk.errors, "account.notFound");
    bank_free(desk.bank);
}

TEST(accounts_summaries_list_open_accounts_by_product_then_balance)
{
    Bank *bank = seeded_bank();
    const AccountService *service = &bank->account_service;
    Id customer_id = new_customer(bank, default_registration()).id;
    Account *a;
    Account *b;
    Account *c;
    Amount balance;
    Errors errors = {0};
    REQUIRE(accounts_open(service, customer_id, "SAV", "EUR", 0, &a, &errors) == BANK_OK);
    REQUIRE(accounts_open(service, customer_id, "CUR", "EUR", 0, &b, &errors) == BANK_OK);
    REQUIRE(accounts_open(service, customer_id, "CUR", "EUR", 0, &c, &errors) == BANK_OK);
    REQUIRE(accounts_deposit(service, c->id, WHOLE(50), "x", &balance, &errors) == BANK_OK);
    REQUIRE(accounts_close(service, a->id, &errors) == BANK_OK);

    AccountSummaryList summaries = accounts_summaries(service, customer_id);
    REQUIRE(summaries.count == 2);
    CHECK(id_equals(summaries.items[0].id, c->id));
    CHECK(id_equals(summaries.items[1].id, b->id));
    free(summaries.items);
    bank_free(bank);
}
