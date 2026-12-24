#include <stdlib.h>
#include <string.h>

#include "application/credit_card/calculator.h"
#include "application/credit_card/service.h"
#include "check.h"

TEST(credit_card_apr_adds_risk_and_long_term_margins_within_bounds)
{
    static const struct {
        RiskRating risk;
        int months;
        Rate want;
    } cases[] = {
        {RISK_LOW, 12, 149000},
        {RISK_MEDIUM, 25, 169000},
        {RISK_HIGH, 24, 189000},
        {RISK_PROHIBITED, 36, 234000},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(credit_card_apr(cases[i].risk, cases[i].months), cases[i].want);
    }
}

TEST(credit_card_monthly_payment_amortizes_the_principal)
{
    static const struct {
        Amount principal;
        int months;
        Rate rate;
        Amount want;
    } cases[] = {
        {WHOLE(10000), 12, 50000, 85607},
        {WHOLE(250000), 240, 40000, 151495},
        {WHOLE(5000), 36, 120000, 16607},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Amount payment = credit_card_monthly_payment(cases[i].principal, cases[i].months, cases[i].rate);
        CHECK(payment >= cases[i].want - 2 && payment <= cases[i].want + 2);
    }
}

TEST(credit_card_zero_rate_splits_the_principal_evenly)
{
    CHECK_INT(credit_card_monthly_payment(WHOLE(1200), 12, 0), WHOLE(100));
}

TEST(credit_card_has_nothing_to_pay_without_principal_or_term)
{
    CHECK_INT(credit_card_monthly_payment(0, 12, 50000), 0);
    CHECK_INT(credit_card_monthly_payment(WHOLE(1000), 0, 50000), 0);
}

TEST(credit_card_affordability_compares_the_payment_with_income)
{
    static const struct {
        Amount payment;
        Amount income;
        bool want;
    } cases[] = {
        {WHOLE(100), WHOLE(4000), true},
        {40001, WHOLE(4000), false},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(credit_card_is_affordable(cases[i].payment, cases[i].income), cases[i].want);
    }
}

TEST(credit_card_schedule_pays_off_the_loan)
{
    CreditCardLine lines[24];
    credit_card_schedule(WHOLE(6000), 24, 60000, lines);
    CHECK_INT(lines[23].remaining, 0);
    CHECK_INT(lines[0].interest, WHOLE(30));

    Amount principal = 0;
    for (size_t i = 0; i < COUNT_OF(lines); i++) {
        principal += lines[i].principal;
    }

    CHECK_INT(principal, WHOLE(6000));
}

static ProductContract contract(int term, Date start, Amount amount)
{
    return (ProductContract){
        .id = {{0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF}},
        .customer_id = id_new(),
        .account_id = id_new(),
        .product = CREDIT_CARD_CODE,
        .amount = amount,
        .term_months = term,
        .rate = 42500,
        .tier = TIER_SILVER,
        .starts_on = start,
    };
}

TEST(credit_card_term_is_written_out)
{
    Date today = date_new(2026, 6, 15);
    ProductContract open_ended = contract(0, today, 123450);
    ProductContract long_term = contract(30, today, 123450);
    CHECK_TEXT(credit_card_to_view(&open_ended, today).term.text, "open-ended");
    CHECK_TEXT(credit_card_to_view(&long_term, today).term.text, "2 years 6 months");
}

TEST(credit_card_view_shows_reference_amount_and_status)
{
    Date today = date_new(2026, 6, 15);
    ProductContract ended = contract(12, date_add_months(today, -13), 123450);
    ContractView view = credit_card_to_view(&ended, today);
    CHECK_TEXT(view.reference.text, "CRE10-01234567");
    CHECK_TEXT(view.amount.text, "1,234.50");
    CHECK_TEXT(view.tier.text, "silver");
    CHECK_TEXT(view.status, "ended");

    ProductContract pending = contract(12, today + 1, 123450);
    CHECK_TEXT(credit_card_to_view(&pending, today).status, "pending");

    ProductContract both[] = {contract(0, today, 123450), contract(0, today, WHOLE(2000))};
    ContractView *views = credit_card_to_views(both, COUNT_OF(both), today);
    CHECK_TEXT(views[0].amount.text, "2,000.00");
    CHECK_TEXT(views[1].amount.text, "1,234.50");
    free(views);
}

TEST(credit_card_accepts_a_complete_request)
{
    ProductRequest request = {.customer_id = id_new(), .amount = WHOLE(2000), .term_months = 36, .currency = "EUR"};
    Errors errors = {0};
    credit_card_validate(&request, &errors);
    CHECK_INT(errors.count, 0);
}

TEST(credit_card_reports_a_broken_rule_by_code)
{
    static const struct {
        Amount amount;
        int term;
        const char *currency;
        const char *code;
    } cases[] = {
        {0, 36, "EUR", "amount.positive"},
        {WHOLE(25001), 36, "EUR", "amount.max"},
        {WHOLE(100), 37, "EUR", "term.range"},
        {WHOLE(100), 36, "XYZ", "currency.unsupported"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        ProductRequest request = {id_new(), cases[i].amount, cases[i].term, cases[i].currency, NULL};
        Errors errors = {0};
        credit_card_validate(&request, &errors);
        REQUIRE(errors.count == 1);
        CHECK_TEXT(errors.items[0].code, cases[i].code);
    }
}

TEST(credit_card_reports_a_missing_customer_and_a_long_purpose_together)
{
    char purpose[202] = "";
    memset(purpose, 'x', 201);
    ProductRequest request = {.amount = WHOLE(2000), .term_months = 36, .currency = "EUR", .purpose = purpose};
    Errors errors = {0};
    credit_card_validate(&request, &errors);
    REQUIRE(errors.count == 2);
    CHECK_TEXT(errors.items[0].code, "customer.required");
    CHECK_TEXT(errors.items[1].code, "purpose.length");
}
