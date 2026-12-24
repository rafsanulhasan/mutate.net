#include "application/compliance/service.h"

#include <stdlib.h>
#include <string.h>

#include "bank_fixture.h"
#include "check.h"

static ProductRequest request(Id customer_id, Amount amount)
{
    return (ProductRequest){.customer_id = customer_id, .amount = amount, .term_months = 0, .currency = "EUR"};
}

TEST(compliance_quote_for_an_eligible_customer_succeeds)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, default_registration());
    ProductRequest wanted = request(customer.id, WHOLE(500));
    Quote quote;
    Errors errors = {0};
    REQUIRE(compliance_quote(&bank->compliance, &wanted, &quote, &errors) == BANK_OK);
    CHECK_INT(quote.amount, WHOLE(500));
    CHECK_INT(quote.tier, TIER_BRONZE);
    CHECK(!quote.manual_review);
    CHECK_INT(quote.rate, 250000);
    CHECK_INT(quote.monthly_amount, 50);
    bank_free(bank);
}

TEST(compliance_quote_for_an_unknown_customer_fails)
{
    Bank *bank = seeded_bank();
    ProductRequest wanted = request(id_new(), WHOLE(500));
    Quote quote;
    Errors errors = {0};
    CHECK_REFUSED(compliance_quote(&bank->compliance, &wanted, &quote, &errors), errors, "customer.notFound");
    bank_free(bank);
}

TEST(compliance_quote_for_a_customer_outside_the_markets_is_refused)
{
    Bank *bank = seeded_bank();
    RegisterCustomer abroad = default_registration();
    abroad.country = "PT";
    ProductRequest wanted = request(new_customer(bank, abroad).id, WHOLE(500));
    Quote quote;
    Errors errors = {0};
    CHECK_REFUSED(compliance_quote(&bank->compliance, &wanted, &quote, &errors), errors, "customer.notEligible");
    bank_free(bank);
}

TEST(compliance_refuses_an_invalid_request_before_it_looks_up_the_customer)
{
    Bank *bank = seeded_bank();
    ProductRequest wanted = request(id_new(), 0);
    Quote quote;
    Errors errors = {0};
    CHECK_REFUSED(compliance_quote(&bank->compliance, &wanted, &quote, &errors), errors, "amount.positive");
    CHECK(!errors_have_code(&errors, "customer.notFound"));
    bank_free(bank);
}

TEST(compliance_open_books_the_contract_and_notifies)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, default_registration());
    ProductRequest wanted = request(customer.id, WHOLE(500));
    ProductContract contract;
    Errors errors = {0};
    REQUIRE(compliance_open(&bank->compliance, &wanted, &contract, &errors) == BANK_OK);
    CHECK_TEXT(contract.product, "COM10");
    CHECK_INT(contract.starts_on, date_new(2026, 6, 15));

    const Account *account = account_repository_get(bank->accounts, contract.account_id);
    REQUIRE(account != NULL);
    CHECK_INT(account->balance, 49950);
    CHECK(was_notified(bank, customer.id, "COM10.opened"));

    ContractList held = contract_repository_by_customer(bank->compliance.contracts, customer.id);
    CHECK_INT(held.count, 1);
    free(held.items);
    bank_free(bank);
}

TEST(compliance_month_end_books_interest_and_fees_for_open_contracts)
{
    Bank *bank = slow_bank();
    ProductRequest wanted = request(new_customer(bank, default_registration()).id, WHOLE(500));
    ProductContract contract;
    MonthEndResult result;
    Errors errors = {0};
    REQUIRE(compliance_open(&bank->compliance, &wanted, &contract, &errors) == BANK_OK);
    REQUIRE(compliance_apply_month_end(&bank->compliance, date_new(2026, 6, 30), &result) == BANK_OK);
    CHECK_INT(result.contracts, 1);
    CHECK_INT(result.credited, 0);
    CHECK_INT(result.charged, 0);
    bank_free(bank);
}
