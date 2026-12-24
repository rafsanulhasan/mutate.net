#include <string.h>

#include "bank_fixture.h"
#include "check.h"
#include "product_desk.h"

// What the scoring products and the lenders refuse once they know the customer.

static Errors open_and_fail(const char *code, RegisterCustomer registration, Amount amount, int term)
{
    Bank *bank = empty_bank();
    const ProductDesk *desk = desk_for(code);
    ProductRequest request = {new_customer(bank, registration).id, amount, term, "EUR", NULL};
    ProductContract contract;
    Errors errors = {0};
    desk->open(service_of(desk, bank), &request, &contract, &errors);
    bank_free(bank);
    return errors;
}

TEST(risk_a_large_amount_from_a_new_customer_abroad_is_blocked)
{
    static const struct {
        const char *code;
        Amount amount;
    } cases[] = {{"PAY8", WHOLE(10001)}, {"FRA5", WHOLE(5001)}, {"FOR15", WHOLE(20001)}, {"COM10", WHOLE(15001)}};

    RegisterCustomer abroad = default_registration();
    abroad.country = "BE";
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Errors errors = open_and_fail(cases[i].code, abroad, cases[i].amount, 0);
        REQUIRE(errors.count == 1);
        CHECK_TEXT(errors.items[0].code, "risk.blocked");
        CHECK_TEXT(errors.items[0].message, "Blocked with a score of 80.");
    }
}

TEST(risk_a_medium_amount_from_a_new_customer_is_reviewed_unless_the_product_allows_more)
{
    static const struct {
        const char *code;
        Amount amount;
        bool reviewed;
    } cases[] = {{"PAY8", WHOLE(2501), true}, {"FRA5", WHOLE(1001), true}, {"FOR15", WHOLE(5001), false}, {"COM10", WHOLE(3001), true}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Errors errors = open_and_fail(cases[i].code, default_registration(), cases[i].amount, 0);
        CHECK_INT(errors_have_code(&errors, "review.required"), cases[i].reviewed);
    }
}

TEST(risk_a_loan_must_fit_the_income)
{
    static const struct {
        const char *code;
        int term;
        const char *message;
    } cases[] = {
        {"MOR8", 60, "A payment of 217.76 is too high for the income."},
        {"PER12", 60, "A payment of 234.23 is too high for the income."},
        {"CAR7", 60, "A payment of 229.21 is too high for the income."},
        {"CRE10", 36, "A payment of 415.40 is too high for the income."},
    };
    RegisterCustomer registration = default_registration();
    registration.monthly_income = WHOLE(400);
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Errors errors = open_and_fail(cases[i].code, registration, WHOLE(12000), cases[i].term);
        REQUIRE(errors.count == 1);
        CHECK_TEXT(errors.items[0].code, "loan.unaffordable");
        CHECK_TEXT(errors.items[0].message, cases[i].message);
    }
}
