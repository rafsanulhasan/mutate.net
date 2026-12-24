#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "bank_fixture.h"
#include "check.h"
#include "product_desk.h"
#include "support/sort.h"
#include "support/text.h"

// Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
// and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
// the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.

static RegisterCustomer with_income(Amount income)
{
    RegisterCustomer registration = default_registration();
    registration.monthly_income = income;
    return registration;
}

static ProductContract open_contract(const Bank *bank, const ProductDesk *desk, Id customer_id, Amount amount)
{
    ProductRequest request = {customer_id, amount, desk->term, "EUR", NULL};
    ProductContract contract;
    Errors errors = {0};
    REQUIRE(desk->open(service_of(desk, bank), &request, &contract, &errors) == BANK_OK);
    return contract;
}

// Checks every error of a refused request, as lines of "code: message".
static void check_refusal(const Bank *bank, const ProductDesk *desk, ProductRequest request, const char *want)
{
    ProductContract contract;
    Errors errors = {0};
    CHECK(desk->open(service_of(desk, bank), &request, &contract, &errors) == BANK_REFUSED);
    TextBuffer text = {0};
    for (size_t i = 0; i < errors.count; i++) {
        text_append(&text, "%s: %s\n", errors.items[i].code, errors.items[i].message);
    }

    REQUIRE(text.text != NULL);
    CHECK_TEXT(text.text, want);
    free(text.text);
}

static size_t count_bookings(const Bank *bank, Id account_id)
{
    LedgerEntryList entries = ledger_for_account(bank->ledger, account_id);
    free(entries.items);
    return entries.count;
}

static int compare_bookings(const void *left, const void *right)
{
    return strcmp(((const ShortText *)left)->text, ((const ShortText *)right)->text);
}

// The bookings on an account, sorted by text. The caller frees the result.
static char *write_bookings(const Bank *bank, Id account_id)
{
    ShortText lines[16];
    LedgerEntryList entries = ledger_for_account(bank->ledger, account_id);
    REQUIRE(entries.count > 0 && entries.count <= COUNT_OF(lines));
    for (size_t i = 0; i < entries.count; i++) {
        const LedgerEntry *entry = &entries.items[i];
        snprintf(lines[i].text, sizeof lines[i].text, "%.24s %.14s", entry->description, amount_text(ledger_entry_signed_amount(entry)).text);
    }

    stable_sort(lines, entries.count, sizeof lines[0], compare_bookings);
    TextBuffer text = {0};
    for (size_t i = 0; i < entries.count; i++) {
        text_append(&text, "%s%s", i > 0 ? ", " : "", lines[i].text);
    }

    free(entries.items);
    return text.text;
}

static void check_limits(const char *code, Amount max_amount, int min_term, int max_term)
{
    Bank *bank = empty_bank();
    const ProductDesk *desk = desk_for(code);
    char purpose[202] = "";
    memset(purpose, 'x', 201);
    char want[400];
    snprintf(want, sizeof want,
        "customer.required: A customer is required.\n"
        "amount.max: The amount may not exceed %lld.\n"
        "term.range: The term must be %d to %d months.\n"
        "currency.unsupported: The currency is not supported.\n"
        "purpose.length: The purpose is too long.\n",
        (long long)max_amount / 100, min_term, max_term);
    check_refusal(bank, desk, (ProductRequest){{{0}}, max_amount + 1, max_term + 1, "XYZ", purpose}, want);

    snprintf(want, sizeof want,
        "amount.positive: The amount must be positive.\n"
        "term.range: The term must be %d to %d months.\n",
        min_term, max_term);
    check_refusal(bank, desk, (ProductRequest){id_new(), 0, min_term - 1, "EUR", NULL}, want);

    // The limits themselves are allowed; what is wrong here is only the customer.
    purpose[200] = '\0';
    const char *unknown = "customer.notFound: customer was not found.\n";
    check_refusal(bank, desk, (ProductRequest){id_new(), max_amount, min_term, "EUR", purpose}, unknown);
    check_refusal(bank, desk, (ProductRequest){id_new(), max_amount, max_term, "EUR", purpose}, unknown);
    bank_free(bank);
}

TEST(journey_a_request_over_the_limits_is_told_every_reason)
{
    check_limits("SAV7", WHOLE(1000000), 0, 0);
    check_limits("CHE8", WHOLE(250000), 0, 0);
    check_limits("TER11", WHOLE(2000000), 3, 120);
    check_limits("REW7", WHOLE(100000), 0, 0);
    check_limits("MOR8", WHOLE(1500000), 60, 360);
    check_limits("PER12", WHOLE(75000), 6, 96);
    check_limits("CAR7", WHOLE(120000), 12, 84);
    check_limits("CRE10", WHOLE(25000), 1, 36);
    check_limits("PAY8", WHOLE(500000), 0, 0);
    check_limits("FRA5", WHOLE(10000000), 0, 0);
    check_limits("FOR15", WHOLE(1000000), 0, 0);
    check_limits("COM10", WHOLE(10000000), 0, 0);
}

TEST(journey_customers_the_product_is_not_for_are_told_why)
{
    for (size_t i = 0; i < BANK_PRODUCTS; i++) {
        Bank *bank = empty_bank();
        const ProductDesk *desk = &product_desks[i];
        RegisterCustomer abroad = default_registration();
        abroad.country = "PT";
        ProductRequest request = {new_customer(bank, abroad).id, WHOLE(1000), desk->term, "EUR", NULL};
        check_refusal(bank, desk, request, "customer.notEligible: The customer may not hold this product.\n");

        RegisterCustomer business = with_income(WHOLE(60000));
        business.segment = SEGMENT_BUSINESS;
        Customer high_risk = new_customer(bank, business);
        CHECK_INT(high_risk.risk, RISK_HIGH);
        request.customer_id = high_risk.id;
        check_refusal(bank, desk, request, "review.required: The request needs a manual review.\n");
        CHECK_INT(desk->portfolio(service_of(desk, bank)), 0);
        bank_free(bank);
    }
}

TEST(journey_a_contract_is_shown_and_announced)
{
    static const struct {
        const char *code;
        const char *rate;
        const char *term;
    } cases[] = {
        {"SAV7", "2.03 %", "open-ended"},
        {"CHE8", "0.28 %", "open-ended"},
        {"TER11", "3.13 %", "3 years"},
        {"REW7", "0.98 %", "open-ended"},
        {"MOR8", "3.40 %", "5 years 6 months"},
        {"PER12", "6.40 %", "3 years"},
        {"CAR7", "5.00 %", "3 years"},
        {"CRE10", "14.90 %", "3 years"},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Bank *bank = empty_bank();
        const ProductDesk *desk = desk_for(cases[i].code);
        ProductContract contract = open_contract(bank, desk, new_customer(bank, with_income(WHOLE(9000))).id, WHOLE(10000));
        char reference[20];
        snprintf(reference, sizeof reference, "%s-%.8s", cases[i].code, id_short_text(contract.id).text);

        ContractView *view = desk->to_views(&contract, 1, contract.starts_on);
        CHECK_TEXT(view->reference.text, reference);
        CHECK_TEXT(view->amount.text, "10,000.00");
        CHECK_TEXT(view->rate.text, cases[i].rate);
        CHECK_TEXT(view->tier.text, "silver");
        CHECK_TEXT(view->term.text, cases[i].term);
        CHECK_TEXT(view->status, "active");
        free(view);

        REQUIRE(bank->notifications.count == 1);
        const NotificationValues *values = &bank->notifications.sent[0].values;
        CHECK_TEXT(values->amount.text, "10000.00");
        CHECK_TEXT(values->rate.text, cases[i].rate);
        CHECK_TEXT(values->tier, "Silver");
        bank_free(bank);
    }
}

TEST(journey_the_portfolio_adds_up_contracts_and_tiers)
{
    for (size_t i = 0; i < BANK_PRODUCTS; i++) {
        Bank *bank = empty_bank();
        const ProductDesk *desk = &product_desks[i];
        RegisterCustomer premier = with_income(WHOLE(9000));
        premier.segment = SEGMENT_PREMIER;
        Id retail_id = new_customer(bank, with_income(WHOLE(9000))).id;
        Id premier_id = new_customer(bank, premier).id;
        ProductContract small = open_contract(bank, desk, retail_id, WHOLE(600));
        ProductContract other = open_contract(bank, desk, retail_id, WHOLE(700));
        ProductContract silver = open_contract(bank, desk, premier_id, WHOLE(800));
        CHECK_INT(desk->portfolio(service_of(desk, bank)), WHOLE(2100));

        TierMix mix = desk->tier_mix(service_of(desk, bank));
        CHECK_INT(mix.count[TIER_BRONZE], 2);
        CHECK_INT(mix.count[TIER_SILVER], 1);
        CHECK_INT(mix.count[TIER_GOLD], 0);

        ProductContract contracts[] = {small, silver, other};
        ContractView *views = desk->to_views(contracts, COUNT_OF(contracts), small.starts_on);
        CHECK_TEXT(views[0].amount.text, "800.00");
        CHECK_TEXT(views[1].amount.text, "700.00");
        CHECK_TEXT(views[2].amount.text, "600.00");
        free(views);

        ContractView *before = desk->to_views(&small, 1, small.starts_on - 1);
        CHECK_TEXT(before->status, "pending");
        free(before);
        bank_free(bank);
    }
}

TEST(journey_month_end_passes_over_frozen_accounts)
{
    for (size_t i = 0; i < BANK_PRODUCTS; i++) {
        Bank *bank = empty_bank();
        const ProductDesk *desk = &product_desks[i];
        Id customer_id = new_customer(bank, with_income(WHOLE(9000))).id;
        ProductContract frozen = open_contract(bank, desk, customer_id, WHOLE(1000));
        ProductContract open = open_contract(bank, desk, customer_id, WHOLE(1000));
        REQUIRE(account_freeze(account_repository_get(bank->accounts, frozen.account_id)) == BANK_OK);

        size_t before = count_bookings(bank, frozen.account_id);
        MonthEndResult result;
        REQUIRE(desk->apply_month_end(service_of(desk, bank), date_new(2026, 6, 30), &result) == BANK_OK);
        CHECK_TEXT(result.product, desk->code);
        CHECK_INT(result.contracts, 1);
        CHECK_INT(count_bookings(bank, frozen.account_id), before);
        CHECK_INT(account_repository_get(bank->accounts, open.account_id)->balance, ledger_total(bank, open.account_id));
        bank_free(bank);
    }
}

static void check_story(const char *code, const char *bookings, const char *totals)
{
    Bank *bank = empty_bank();
    const ProductDesk *desk = desk_for(code);
    ProductContract contract = open_contract(bank, desk, new_customer(bank, with_income(WHOLE(9000))).id, WHOLE(1000));

    // A loan account has nothing to withdraw, so this is refused there.
    Amount balance;
    Errors errors = {0};
    accounts_withdraw(&bank->account_service, contract.account_id, WHOLE(400), "Cash", &balance, &errors);

    MonthEndResult first;
    MonthEndResult second;
    REQUIRE(desk->apply_month_end(service_of(desk, bank), date_new(2026, 6, 30), &first) == BANK_OK);
    REQUIRE(desk->apply_month_end(service_of(desk, bank), date_new(2028, 7, 31), &second) == BANK_OK);

    char *booked = write_bookings(bank, contract.account_id);
    CHECK_TEXT(booked, bookings);
    free(booked);

    char text[170];
    snprintf(text, sizeof text, "%s/%s, %s/%s", amount_text(first.credited).text, amount_text(first.charged).text, amount_text(second.credited).text, amount_text(second.charged).text);
    CHECK_TEXT(text, totals);
    bank_free(bank);
}

TEST(journey_the_ledger_tells_the_whole_story)
{
    check_story("SAV7",
        "Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00",
        "0.75/4.00, 0.87/4.00");
    check_story("CHE8",
        "Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00",
        "0.05/0.00, 0.18/0.00");
    check_story("TER11",
        "Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00",
        "1.25/5.00, 1.37/5.00");
    check_story("REW7",
        "Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00",
        "0.25/0.00, 0.38/0.00");
    check_story("MOR8",
        "Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25",
        "16.86/3.25, 16.86/3.21");
    check_story("PER12",
        "Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75",
        "30.83/5.75, 30.83/5.61");
    check_story("CAR7",
        "Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58",
        "30.20/4.58, 30.20/4.47");
    check_story("CRE10",
        "Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83",
        "34.86/12.83, 34.86/12.55");
    check_story("PAY8",
        "Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50",
        "0.00/0.60, 0.00/0.60");
    check_story("FRA5",
        "Cash -400.00, Funding 1000.00",
        "0.00/0.00, 0.00/0.00");
    check_story("FOR15",
        "Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00",
        "0.00/1.60, 0.00/1.60");
    check_story("COM10",
        "Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00",
        "0.00/0.40, 0.00/0.40");
}
