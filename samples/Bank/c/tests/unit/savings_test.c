#include <stdlib.h>
#include <string.h>

#include "application/savings/calculator.h"
#include "application/savings/service.h"
#include "check.h"

TEST(savings_annual_rate_follows_the_balance_tiers)
{
    static const struct {
        Amount balance;
        int tenure;
        Rate want;
    } cases[] = {
        {WHOLE(4999), 0, 15000},
        {WHOLE(5000), 12, 19000},
        {WHOLE(50000), 30, 26500},
        {WHOLE(100000), 36, 26500},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(savings_annual_rate(cases[i].balance, cases[i].tenure), cases[i].want);
    }
}

TEST(savings_monthly_interest_is_rounded_to_cents)
{
    static const struct {
        Amount balance;
        int tenure;
        Amount want;
    } cases[] = {
        {0, 0, 0},
        {WHOLE(5500), 0, 871},
        {WHOLE(51000), 30, 11262},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(savings_monthly_interest(cases[i].balance, cases[i].tenure), cases[i].want);
    }
}

TEST(savings_fee_charges_low_balances_and_extra_transactions_up_to_the_cap)
{
    static const struct {
        Amount balance;
        int transactions;
        Amount want;
    } cases[] = {
        {WHOLE(999), 8, 475},
        {WHOLE(1000), 5, 0},
        {WHOLE(1010), 1005, WHOLE(15)},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        CHECK_INT(savings_fee(cases[i].balance, cases[i].transactions), cases[i].want);
    }
}

TEST(savings_projection_compounds_interest_less_fees)
{
    CHECK_INT(savings_project(WHOLE(5000), 12, 0), 509583);
}

TEST(savings_interest_schedule_has_a_line_per_month)
{
    Amount schedule[3] = {0};
    savings_interest_schedule(WHOLE(50000), 3, 23, schedule);
    CHECK_INT(schedule[0], WHOLE(100));
    CHECK(schedule[2] >= schedule[0]);
}

static ProductContract contract(int term, Date start, Amount amount)
{
    return (ProductContract){
        .id = {{0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF}},
        .customer_id = id_new(),
        .account_id = id_new(),
        .product = SAVINGS_CODE,
        .amount = amount,
        .term_months = term,
        .rate = 42500,
        .tier = TIER_SILVER,
        .starts_on = start,
    };
}

TEST(savings_term_is_written_out)
{
    Date today = date_new(2026, 6, 15);
    ProductContract open_ended = contract(0, today, 123450);
    ProductContract long_term = contract(30, today, 123450);
    CHECK_TEXT(savings_to_view(&open_ended, today).term.text, "open-ended");
    CHECK_TEXT(savings_to_view(&long_term, today).term.text, "2 years 6 months");
}

TEST(savings_view_shows_reference_amount_and_status)
{
    Date today = date_new(2026, 6, 15);
    ProductContract ended = contract(12, date_add_months(today, -13), 123450);
    ContractView view = savings_to_view(&ended, today);
    CHECK_TEXT(view.reference.text, "SAV7-01234567");
    CHECK_TEXT(view.amount.text, "1,234.50");
    CHECK_TEXT(view.tier.text, "silver");
    CHECK_TEXT(view.status, "ended");

    ProductContract pending = contract(12, today + 1, 123450);
    CHECK_TEXT(savings_to_view(&pending, today).status, "pending");

    ProductContract both[] = {contract(0, today, 123450), contract(0, today, WHOLE(2000))};
    ContractView *views = savings_to_views(both, COUNT_OF(both), today);
    CHECK_TEXT(views[0].amount.text, "2,000.00");
    CHECK_TEXT(views[1].amount.text, "1,234.50");
    free(views);
}

TEST(savings_accepts_a_complete_request)
{
    ProductRequest request = {.customer_id = id_new(), .amount = WHOLE(2000), .term_months = 0, .currency = "EUR"};
    Errors errors = {0};
    savings_validate(&request, &errors);
    CHECK_INT(errors.count, 0);
}

TEST(savings_reports_a_broken_rule_by_code)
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
        savings_validate(&request, &errors);
        REQUIRE(errors.count == 1);
        CHECK_TEXT(errors.items[0].code, cases[i].code);
    }
}

TEST(savings_reports_a_missing_customer_and_a_long_purpose_together)
{
    char purpose[202] = "";
    memset(purpose, 'x', 201);
    ProductRequest request = {.amount = WHOLE(2000), .term_months = 0, .currency = "EUR", .purpose = purpose};
    Errors errors = {0};
    savings_validate(&request, &errors);
    REQUIRE(errors.count == 2);
    CHECK_TEXT(errors.items[0].code, "customer.required");
    CHECK_TEXT(errors.items[1].code, "purpose.length");
}
