#include "application/customers.h"

#include "bank_fixture.h"
#include "check.h"

static RegisterCustomer registration(const char *name, const char *country, int birth_year)
{
    return (RegisterCustomer){name, date_new(birth_year, 1, 1), country, SEGMENT_RETAIL, WHOLE(1000)};
}

static void check_registration_refused(RegisterCustomer request, const char *code)
{
    Bank *bank = seeded_bank();
    Customer customer;
    Errors errors = {0};
    CHECK_REFUSED(customers_register(&bank->customer_service, &request, &customer, &errors), errors, code);
    bank_free(bank);
}

TEST(customers_initial_risk_adds_up_points)
{
    static const struct {
        const char *country;
        Segment segment;
        Amount income;
        RiskRating want;
    } cases[] = {
        {"NL", SEGMENT_RETAIL, WHOLE(4000), RISK_LOW},
        {"NL", SEGMENT_BUSINESS, WHOLE(4000), RISK_MEDIUM},
        {"PT", SEGMENT_RETAIL, WHOLE(4000), RISK_MEDIUM},
        {"PT", SEGMENT_BUSINESS, 0, RISK_HIGH},
        {"DE", SEGMENT_RETAIL, WHOLE(60000), RISK_MEDIUM},
        {"LU", SEGMENT_PREMIER, 0, RISK_MEDIUM},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        RegisterCustomer request = {"A", date_new(1980, 1, 1), cases[i].country, cases[i].segment, cases[i].income};
        CHECK_INT(customers_initial_risk(&request), cases[i].want);
    }
}

TEST(customers_invalid_registrations_are_refused)
{
    check_registration_refused(registration("", "NL", 1990), "name.required");
    check_registration_refused(registration("Ann", "nl", 1990), "country.format");
    check_registration_refused(registration("Ann", "XX", 1990), "country.sanctioned");
}

TEST(customers_birth_date_in_the_future_is_refused)
{
    check_registration_refused(registration("Ann", "NL", 2027), "dob.future");
}

TEST(customers_registration_trims_the_name_and_stores_the_customer)
{
    Bank *bank = seeded_bank();
    Customer customer = new_customer(bank, registration("  Ann Smit ", "NL", 1990));
    Customer stored;
    CHECK_TEXT(customer.name, "Ann Smit");
    CHECK(customer_repository_get(bank->customers, customer.id, &stored));
    bank_free(bank);
}

TEST(customers_risk_review_raises_the_rating_of_deeply_overdrawn_customers)
{
    Bank *bank = seeded_bank();
    RegisterCustomer request = default_registration();
    request.monthly_income = WHOLE(100);
    Customer customer = new_customer(bank, request);
    Account *account = new_account(bank, customer.id, "EUR", 0, WHOLE(1000));
    Amount balance;
    Errors errors = {0};
    REQUIRE(accounts_withdraw(&bank->account_service, account->id, WHOLE(400), "x", &balance, &errors) == BANK_OK);

    Customer reviewed;
    REQUIRE(customers_review_risk(&bank->customer_service, customer.id, &reviewed, &errors) == BANK_OK);
    CHECK_INT(reviewed.risk, RISK_MEDIUM);
    bank_free(bank);
}

TEST(customers_risk_review_lowers_medium_customers_in_good_standing)
{
    Bank *bank = seeded_bank();
    RegisterCustomer request = default_registration();
    request.segment = SEGMENT_BUSINESS;
    Customer customer = new_customer(bank, request);
    CHECK_INT(customer.risk, RISK_MEDIUM);

    static const char *const products[] = {"CUR", "SAV"};
    Errors errors = {0};
    for (size_t i = 0; i < COUNT_OF(products); i++) {
        Account *account;
        REQUIRE(accounts_open(&bank->account_service, customer.id, products[i], "EUR", 0, &account, &errors) == BANK_OK);
    }

    Customer reviewed;
    REQUIRE(customers_review_risk(&bank->customer_service, customer.id, &reviewed, &errors) == BANK_OK);
    CHECK_INT(reviewed.risk, RISK_LOW);
    CHECK_REFUSED(customers_review_risk(&bank->customer_service, id_new(), &reviewed, &errors), errors, "customer.notFound");
    bank_free(bank);
}
