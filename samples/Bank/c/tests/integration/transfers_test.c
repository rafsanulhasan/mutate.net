#include "application/transfers.h"

#include <stdlib.h>

#include "bank_fixture.h"
#include "check.h"

// A bank with two more accounts of one customer, the first one funded.
typedef struct {
    Bank *bank;
    Account *from;
    Account *to;
    Receipt receipt;
    Errors errors;
} Pair;

static Pair open_pair_for(RegisterCustomer registration, const char *from, const char *to, Amount balance)
{
    Bank *bank = seeded_bank();
    Id customer_id = new_customer(bank, registration).id;
    return (Pair){.bank = bank, .from = new_account(bank, customer_id, from, balance, 0), .to = new_account(bank, customer_id, to, 0, 0)};
}

static Pair open_pair(const char *from, const char *to, Amount balance)
{
    return open_pair_for(default_registration(), from, to, balance);
}

static Status transfer(Pair *pair, Id from, Id to, Amount amount, const char *reference, bool instant)
{
    TransferRequest request = {from, to, amount, reference, instant};
    return transfers_transfer(&pair->bank->transfer_service, &request, &pair->receipt, &pair->errors);
}

static Status move(Pair *pair, Amount amount, const char *reference)
{
    return transfer(pair, pair->from->id, pair->to->id, amount, reference, false);
}

TEST(transfer_moves_the_amount)
{
    Pair pair = open_pair("EUR", "EUR", WHOLE(1000));
    REQUIRE(move(&pair, WHOLE(300), "rent") == BANK_OK);
    CHECK_INT(pair.from->balance, WHOLE(700));
    CHECK_INT(pair.to->balance, WHOLE(300));
    CHECK_INT(pair.receipt.fee, 0);
    CHECK_INT(pair.receipt.rate, RATE_SCALE);
    bank_free(pair.bank);
}

TEST(transfer_costs_a_fee_when_instant)
{
    Pair pair = open_pair("EUR", "EUR", WHOLE(1000));
    REQUIRE(transfer(&pair, pair.from->id, pair.to->id, WHOLE(100), "now", true) == BANK_OK);
    CHECK_INT(pair.receipt.fee, 50);
    CHECK_INT(pair.from->balance, 89950);
    bank_free(pair.bank);
}

TEST(transfer_across_currencies_converts_and_charges)
{
    static const struct {
        const char *from;
        const char *to;
        Amount amount;
        Amount credited;
        Amount fee;
    } cases[] = {
        {"EUR", "USD", WHOLE(1000), 108696, 250},
        {"GBP", "EUR", WHOLE(200), WHOLE(234), WHOLE(2)},
        {"EUR", "JPY", WHOLE(100), WHOLE(16393), WHOLE(2)},
    };
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Pair pair = open_pair(cases[i].from, cases[i].to, WHOLE(5000));
        REQUIRE(move(&pair, cases[i].amount, "fx") == BANK_OK);
        CHECK_INT(pair.to->balance, cases[i].credited);
        CHECK_INT(pair.receipt.fee, cases[i].fee);
        bank_free(pair.bank);
    }
}

TEST(transfer_needs_a_reference)
{
    static const char *const references[] = {"", "   "};
    for (size_t i = 0; i < COUNT_OF(references); i++) {
        Pair pair = open_pair("EUR", "EUR", 0);
        CHECK_REFUSED(move(&pair, WHOLE(1), references[i]), pair.errors, "reference.invalid");
        bank_free(pair.bank);
    }
}

TEST(transfer_refuses_same_account_unknown_account_and_insufficient_funds)
{
    Pair pair = open_pair("EUR", "EUR", WHOLE(50));
    CHECK_REFUSED(transfer(&pair, pair.from->id, pair.from->id, WHOLE(1), "x", false), pair.errors, "transfer.sameAccount");
    CHECK_REFUSED(transfer(&pair, pair.from->id, id_new(), WHOLE(1), "x", false), pair.errors, "account.notFound");
    CHECK_REFUSED(move(&pair, 5001, "x"), pair.errors, "funds.insufficient");
    CHECK_REFUSED(move(&pair, 0, "x"), pair.errors, "amount.positive");
    bank_free(pair.bank);
}

TEST(transfer_that_converts_to_nothing_is_refused)
{
    Pair pair = open_pair("JPY", "EUR", WHOLE(100));
    CHECK_REFUSED(move(&pair, 50, "fx"), pair.errors, "amount.tooSmall");
    CHECK_INT(pair.from->balance, WHOLE(100));
    bank_free(pair.bank);
}

TEST(transfer_of_a_large_amount_by_a_high_risk_customer_needs_review)
{
    RegisterCustomer registration = default_registration();
    registration.country = "PT";
    registration.monthly_income = 0;
    Pair pair = open_pair_for(registration, "EUR", "EUR", WHOLE(20000));
    CHECK_REFUSED(move(&pair, WHOLE(15000), "big"), pair.errors, "transfer.review");
    CHECK(move(&pair, WHOLE(14999), "big") == BANK_OK);
    bank_free(pair.bank);
}

TEST(transfer_batch_runs_instant_transfers_first_and_smallest_first)
{
    Pair pair = open_pair("EUR", "EUR", WHOLE(100));
    TransferRequest requests[] = {
        {pair.from->id, pair.to->id, WHOLE(60), "a", false},
        {pair.from->id, pair.to->id, WHOLE(30), "b", true},
        {pair.from->id, pair.to->id, WHOLE(50), "c", false},
    };
    TransferOutcome *outcomes = transfers_batch(&pair.bank->transfer_service, requests, COUNT_OF(requests));
    CHECK_INT(outcomes[0].status, BANK_OK);
    CHECK_INT(outcomes[1].status, BANK_OK);
    CHECK_INT(outcomes[2].status, BANK_REFUSED);
    CHECK_INT(pair.from->balance, 1950);
    free(outcomes);
    bank_free(pair.bank);
}
