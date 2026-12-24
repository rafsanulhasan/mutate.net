#include "application/personal_loan/service.h"

#include <stdlib.h>
#include <string.h>

#include "bank_fixture.h"
#include "check.h"

static ProductRequest request(Id customer_id, Amount amount)
{
    return (ProductRequest){.customer_id = customer_id, .amount = amount, .term_months = 36, .currency = "EUR"};
}

TEST(personal_loan_quote_for_an_eligible_customer_succeeds)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, default_registration());
    ProductRequest wanted = request(customer.id, WHOLE(2000));
    Quote quote;
    Errors errors = {0};
    REQUIRE(personal_loan_quote(&bank->personal_loan, &wanted, &quote, &errors) == BANK_OK);
    CHECK_INT(quote.amount, WHOLE(2000));
    CHECK_INT(quote.tier, TIER_BRONZE);
    CHECK(!quote.manual_review);
    CHECK_INT(quote.rate, 69000);
    CHECK(quote.monthly_amount >= 6164 && quote.monthly_amount <= 6168);
    bank_free(bank);
}

TEST(personal_loan_quote_for_an_unknown_customer_fails)
{
    Bank *bank = seeded_bank();
    ProductRequest wanted = request(id_new(), WHOLE(2000));
    Quote quote;
    Errors errors = {0};
    CHECK_REFUSED(personal_loan_quote(&bank->personal_loan, &wanted, &quote, &errors), errors, "customer.notFound");
    bank_free(bank);
}

TEST(personal_loan_quote_for_a_customer_outside_the_markets_is_refused)
{
    Bank *bank = seeded_bank();
    RegisterCustomer abroad = default_registration();
    abroad.country = "PT";
    ProductRequest wanted = request(new_customer(bank, abroad).id, WHOLE(2000));
    Quote quote;
    Errors errors = {0};
    CHECK_REFUSED(personal_loan_quote(&bank->personal_loan, &wanted, &quote, &errors), errors, "customer.notEligible");
    bank_free(bank);
}

TEST(personal_loan_refuses_an_invalid_request_before_it_looks_up_the_customer)
{
    Bank *bank = seeded_bank();
    ProductRequest wanted = request(id_new(), 0);
    Quote quote;
    Errors errors = {0};
    CHECK_REFUSED(personal_loan_quote(&bank->personal_loan, &wanted, &quote, &errors), errors, "amount.positive");
    CHECK(!errors_have_code(&errors, "customer.notFound"));
    bank_free(bank);
}

TEST(personal_loan_open_books_the_contract_and_notifies)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, default_registration());
    ProductRequest wanted = request(customer.id, WHOLE(2000));
    ProductContract contract;
    Errors errors = {0};
    REQUIRE(personal_loan_open(&bank->personal_loan, &wanted, &contract, &errors) == BANK_OK);
    CHECK_TEXT(contract.product, "PER12");
    CHECK_INT(contract.starts_on, date_new(2026, 6, 15));

    const Account *account = account_repository_get(bank->accounts, contract.account_id);
    REQUIRE(account != NULL);
    CHECK_INT(account->balance, WHOLE(-2000));
    CHECK(was_notified(bank, customer.id, "PER12.opened"));

    ContractList held = contract_repository_by_customer(bank->personal_loan.contracts, customer.id);
    CHECK_INT(held.count, 1);
    free(held.items);
    bank_free(bank);
}

TEST(personal_loan_month_end_books_interest_and_fees_for_open_contracts)
{
    Bank *bank = slow_bank();
    ProductRequest wanted = request(new_customer(bank, default_registration()).id, WHOLE(2000));
    ProductContract contract;
    MonthEndResult result;
    Errors errors = {0};
    REQUIRE(personal_loan_open(&bank->personal_loan, &wanted, &contract, &errors) == BANK_OK);
    REQUIRE(personal_loan_apply_month_end(&bank->personal_loan, date_new(2026, 6, 30), &result) == BANK_OK);
    CHECK_INT(result.contracts, 1);
    CHECK(result.credited >= 6164 && result.credited <= 6168);
    CHECK(result.charged > 0);
    bank_free(bank);
}
