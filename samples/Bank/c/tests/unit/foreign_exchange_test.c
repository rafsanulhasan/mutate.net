#include <stdlib.h>
#include <string.h>

#include "application/foreign_exchange/calculator.h"
#include "application/foreign_exchange/service.h"
#include "check.h"

TEST(foreign_exchange_score_weighs_the_signals)
{
    static const struct {
        RiskSignals signals;
        int want;
    } cases[] = {
        {{.amount = WHOLE(100), .account_age_days = 400}, 0},
        {{.amount = WHOLE(5001), .country_mismatch = true, .recent_attempts = 1, .account_age_days = 400}, 45},
        {{.amount = WHOLE(20001), .country_mismatch = true, .new_device = true, .recent_attempts = 2, .account_age_days = 10}, 90},
        {{.amount = WHOLE(20001), .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1}, 100},
        {{.amount = WHOLE(5000), .new_device = true, .account_age_days = 30}, 10},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(foreign_exchange_score(&cases[i].signals), cases[i].want);
    }
}

TEST(foreign_exchange_decision_follows_the_thresholds)
{
    static const struct {
        int score;
        Decision want;
    } cases[] = {
        {80, DECISION_BLOCK},
        {45, DECISION_REVIEW},
        {44, DECISION_APPROVE},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(foreign_exchange_decide(cases[i].score), cases[i].want);
    }
}

TEST(foreign_exchange_fee_has_a_floor_a_cap_and_a_surcharge)
{
    static const struct {
        Amount amount;
        bool international;
        Amount want;
    } cases[] = {
        {WHOLE(100), false, WHOLE(1)},
        {WHOLE(100000), true, WHOLE(75)},
        {WHOLE(5000), false, WHOLE(20)},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(foreign_exchange_fee(cases[i].amount, cases[i].international), cases[i].want);
    }
}

TEST(foreign_exchange_summary_counts_decisions)
{
    static const RiskSignals batch[] = {
        {.amount = WHOLE(1), .account_age_days = 400},
        {.amount = WHOLE(1), .account_age_days = 400},
        {.amount = WHOLE(20001), .country_mismatch = true, .new_device = true, .recent_attempts = 9, .account_age_days = 1},
    };
    DecisionCounts summary = foreign_exchange_summarize(batch, COUNT_OF(batch));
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
        .product = FOREIGN_EXCHANGE_CODE,
        .amount = amount,
        .term_months = term,
        .rate = 42500,
        .tier = TIER_SILVER,
        .starts_on = start,
    };
}

TEST(foreign_exchange_term_is_written_out)
{
    Date today = date_new(2026, 6, 15);
    ProductContract open_ended = contract(0, today, 123450);
    ProductContract long_term = contract(30, today, 123450);
    CHECK_TEXT(foreign_exchange_to_view(&open_ended, today).term.text, "open-ended");
    CHECK_TEXT(foreign_exchange_to_view(&long_term, today).term.text, "2 years 6 months");
}

TEST(foreign_exchange_view_shows_reference_amount_and_status)
{
    Date today = date_new(2026, 6, 15);
    ProductContract ended = contract(12, date_add_months(today, -13), 123450);
    ContractView view = foreign_exchange_to_view(&ended, today);
    CHECK_TEXT(view.reference.text, "FOR15-01234567");
    CHECK_TEXT(view.amount.text, "1,234.50");
    CHECK_TEXT(view.tier.text, "silver");
    CHECK_TEXT(view.status, "ended");

    ProductContract pending = contract(12, today + 1, 123450);
    CHECK_TEXT(foreign_exchange_to_view(&pending, today).status, "pending");

    ProductContract both[] = {contract(0, today, 123450), contract(0, today, WHOLE(2000))};
    ContractView *views = foreign_exchange_to_views(both, COUNT_OF(both), today);
    CHECK_TEXT(views[0].amount.text, "2,000.00");
    CHECK_TEXT(views[1].amount.text, "1,234.50");
    free(views);
}

TEST(foreign_exchange_accepts_a_complete_request)
{
    ProductRequest request = {.customer_id = id_new(), .amount = WHOLE(500), .term_months = 0, .currency = "EUR"};
    Errors errors = {0};
    foreign_exchange_validate(&request, &errors);
    CHECK_INT(errors.count, 0);
}

TEST(foreign_exchange_reports_a_broken_rule_by_code)
{
    static const struct {
        Amount amount;
        int term;
        const char *currency;
        const char *code;
    } cases[] = {
        {0, 0, "EUR", "amount.positive"},
        {WHOLE(1000001), 0, "EUR", "amount.max"},
        {WHOLE(100), 1, "EUR", "term.range"},
        {WHOLE(100), 0, "XYZ", "currency.unsupported"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        ProductRequest request = {id_new(), cases[i].amount, cases[i].term, cases[i].currency, NULL};
        Errors errors = {0};
        foreign_exchange_validate(&request, &errors);
        REQUIRE(errors.count == 1);
        CHECK_TEXT(errors.items[0].code, cases[i].code);
    }
}

TEST(foreign_exchange_reports_a_missing_customer_and_a_long_purpose_together)
{
    char purpose[202] = "";
    memset(purpose, 'x', 201);
    ProductRequest request = {.amount = WHOLE(500), .term_months = 0, .currency = "EUR", .purpose = purpose};
    Errors errors = {0};
    foreign_exchange_validate(&request, &errors);
    REQUIRE(errors.count == 2);
    CHECK_TEXT(errors.items[0].code, "customer.required");
    CHECK_TEXT(errors.items[1].code, "purpose.length");
}
