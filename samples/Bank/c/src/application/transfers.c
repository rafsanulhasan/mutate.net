#include "application/transfers.h"

#include <stdlib.h>
#include <string.h>

#include "support/memory.h"
#include "support/sort.h"
#include "support/text.h"

static void post(const TransferService *service, const Account *account, Amount amount, EntryKind kind, const char *description)
{
    LedgerEntry entry = {
        .id = id_new(),
        .account_id = account->id,
        .amount = amount,
        .kind = kind,
        .booked_at = clock_now(service->clock),
        .description = description,
    };
    strcpy(entry.currency, account->currency);
    ledger_post(service->ledger, &entry);
}

Status transfers_transfer(const TransferService *service, const TransferRequest *request, Receipt *receipt, Errors *errors)
{
    if (request->amount <= 0) {
        return refuse(errors, "amount.positive", "The amount must be positive.");
    }

    if (id_equals(request->from, request->to)) {
        return refuse(errors, "transfer.sameAccount", "Pick two different accounts.");
    }

    if (text_is_blank(request->reference) || text_length(request->reference) > MAX_REFERENCE_LENGTH) {
        return refuse(errors, "reference.invalid", "A reference of 1 to 140 characters is required.");
    }

    Account *from = account_repository_get(service->accounts, request->from);
    Account *to = account_repository_get(service->accounts, request->to);
    if (from == NULL || to == NULL) {
        return refuse_not_found(errors, "account");
    }

    if (from->status != ACCOUNT_OPEN || to->status != ACCOUNT_OPEN) {
        return refuse(errors, "account.notOpen", "Both accounts must be open.");
    }

    Customer owner;
    if (!customer_repository_get(service->customers, from->customer_id, &owner)) {
        return refuse_not_found(errors, "customer");
    }

    if (request->amount >= LARGE_TRANSFER && owner.risk >= RISK_HIGH) {
        return refuse(errors, "transfer.review", "Large transfers of high-risk customers need a review.");
    }

    Rate rate = RATE_SCALE;
    Amount fee = 0;
    if (request->instant) {
        fee = INSTANT_FEE;
    }

    if (strcmp(from->currency, to->currency) != 0) {
        if (!exchange_rate(from->currency, to->currency, &rate)) {
            return refuse(errors, "fx.unavailable", "No rate for %s/%s.", from->currency, to->currency);
        }

        Amount foreign_fee = div_round(request->amount * FOREIGN_FEE_RATE, RATE_SCALE);
        fee += largest_of(MINIMUM_FOREIGN_FEE, foreign_fee);
    }

    Amount debit = request->amount + fee;
    if (debit > account_available(from)) {
        return refuse(errors, "funds.insufficient", "Only %s is available.", amount_text(account_available(from)).text);
    }

    Amount credit = round_to_currency(request->amount * rate, RATE_SCALE, to->currency);
    if (credit <= 0) {
        return refuse(errors, "amount.tooSmall", "The amount is nothing in %s.", to->currency);
    }

    Status status = account_debit(from, debit);
    if (status != BANK_OK) {
        return status;
    }

    status = account_credit(to, credit);
    if (status != BANK_OK) {
        return status;
    }

    post(service, from, request->amount, KIND_TRANSFER_OUT, request->reference);
    if (fee > 0) {
        post(service, from, fee, KIND_FEE, "Transfer fee");
    }

    post(service, to, credit, KIND_TRANSFER_IN, request->reference);
    *receipt = (Receipt){id_new(), debit, credit, fee, rate};
    return BANK_OK;
}

static int compare_requests(const void *left, const void *right)
{
    const TransferRequest *a = left;
    const TransferRequest *b = right;
    if (a->instant != b->instant) {
        return a->instant ? -1 : 1;
    }

    return compare_numbers(a->amount, b->amount);
}

TransferOutcome *transfers_batch(const TransferService *service, const TransferRequest *requests, size_t count)
{
    TransferRequest *ordered = allocate(count, sizeof *ordered);
    memcpy(ordered, requests, count * sizeof *ordered);
    stable_sort(ordered, count, sizeof *ordered, compare_requests);

    TransferOutcome *outcomes = allocate(count, sizeof *outcomes);
    for (size_t i = 0; i < count; i++) {
        outcomes[i].status = transfers_transfer(service, &ordered[i], &outcomes[i].receipt, &outcomes[i].errors);
    }

    free(ordered);
    return outcomes;
}
