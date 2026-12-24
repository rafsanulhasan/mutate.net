#include <stdlib.h>
#include <string.h>

#include "application/payments/calculator.h"
#include "application/payments/service.h"
#include "check.h"

TEST(payments_score_weighs_the_signals)
{
    static const struct {
        RiskSignals signals;
        int want;
    } cases[] = {
        {{.amount = WHOLE(100), .account_age_days = 400}, 0},
        {{.amount = WHOLE(2501), .country_mismatch = true, .recent_attempts = 1, .account_age_days = 400}, 45},
        {{.amount = WHOLE(10001), .country_mismatch = true, .new_device = true, .recent_attempts = 2, .account_age_days = 10}, 90},
        {{.amount = WHOLE(10001), .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1}, 100},
        {{.amount = WHOLE(2500), .new_device = true, .account_age_days = 30}, 10},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(payments_score(&cases[i].signals), cases[i].want);
    }
}

TEST(payments_decision_follows_the_thresholds)
{
    static const struct {
        int score;
        Decision want;
    } cases[] = {
        {70, DECISION_BLOCK},
        {40, DECISION_REVIEW},
        {39, DECISION_APPROVE},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(payments_decide(cases[i].score), cases[i].want);
    }
}

TEST(payments_fee_has_a_floor_a_cap_and_a_surcharge)
{
    static const struct {
        Amount amount;
        bool international;
        Amount want;
    } cases[] = {
        {WHOLE(100), false, 50},
        {WHOLE(100000), true, WHOLE(25)},
        {WHOLE(5000), false, 750},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(payments_fee(cases[i].amount, cases[i].international), cases[i].want);
    }
}

TEST(payments_summary_counts_decisions)
{
    static const RiskSignals batch[] = {
        {.amount = WHOLE(1), .account_age_days = 400},
        {.amount = WHOLE(1), .account_age_days = 400},
        {.amount = WHOLE(10001), .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1},
    };
    DecisionCounts summary = payments_summarize(batch, COUNT_OF(batch));
    CHECK_INT(summary.count[DECISION_APPROVE], 2);
    CHECK_INT(summary.count[DECISION_BLOCK], 1);
    CHECK_INT(summary.count[DECISION_REVIEW], 0);
}

static ProductContract contract(int term, Date start, Amount amount)
{
    return (ProductContract){
        .id = {{0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF}},
        .customer_id = id_new(),
        .account_id = id_new(),
        .product = PAYMENTS_CODE,
        .amount = amount,
        .term_months = term,
        .rate = 42500,
        .tier = TIER_SILVER,
        .starts_on = start,
    };
}

TEST(payments_term_is_written_out)
{
    Date today = date_new(2026, 6, 15);
    ProductContract open_ended = contract(0, today, 123450);
    ProductContract long_term = contract(30, today, 123450);
    CHECK_TEXT(payments_to_view(&open_ended, today).term.text, "open-ended");
    CHECK_TEXT(payments_to_view(&long_term, today).term.text, "2 years 6 months");
}

TEST(payments_view_shows_reference_amount_and_status)
{
    Date today = date_new(2026, 6, 15);
    ProductContract ended = contract(12, date_add_months(today, -13), 123450);
    ContractView view = payments_to_view(&ended, today);
    CHECK_TEXT(view.reference.text, "PAY8-01234567");
    CHECK_TEXT(view.amount.text, "1,234.50");
    CHECK_TEXT(view.tier.text, "silver");
    CHECK_TEXT(view.status, "ended");

    ProductContract pending = contract(12, today + 1, 123450);
    CHECK_TEXT(payments_to_view(&pending, today).status, "pending");

    ProductContract both[] = {contract(0, today, 123450), contract(0, today, WHOLE(2000))};
    ContractView *views = payments_to_views(both, COUNT_OF(both), today);
    CHECK_TEXT(views[0].amount.text, "2,000.00");
    CHECK_TEXT(views[1].amount.text, "1,234.50");
    free(views);
}

TEST(payments_accepts_a_complete_request)
{
    ProductRequest request = {.customer_id = id_new(), .amount = WHOLE(500), .term_months = 0, .currency = "EUR"};
    Errors errors = {0};
    payments_validate(&request, &errors);
    CHECK_INT(errors.count, 0);
}

TEST(payments_reports_a_broken_rule_by_code)
{
    static const struct {
        Amount amount;
        int term;
        const char *currency;
        const char *code;
    } cases[] = {
        {0, 0, "EUR", "amount.positive"},
        {WHOLE(500001), 0, "EUR", "amount.max"},
        {WHOLE(100), 1, "EUR", "term.range"},
        {WHOLE(100), 0, "XYZ", "currency.unsupported"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        ProductRequest request = {id_new(), cases[i].amount, cases[i].term, cases[i].currency, NULL};
        Errors errors = {0};
        payments_validate(&request, &errors);
        REQUIRE(errors.count == 1);
        CHECK_TEXT(errors.items[0].code, cases[i].code);
    }
}

TEST(payments_reports_a_missing_customer_and_a_long_purpose_together)
{
    char purpose[202] = "";
    memset(purpose, 'x', 201);
    ProductRequest request = {.amount = WHOLE(500), .term_months = 0, .currency = "EUR", .purpose = purpose};
    Errors errors = {0};
    payments_validate(&request, &errors);
    REQUIRE(errors.count == 2);
    CHECK_TEXT(errors.items[0].code, "customer.required");
    CHECK_TEXT(errors.items[1].code, "purpose.length");
}
