#include "application/foreign_exchange/service.h"

#include <ctype.h>
#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "application/foreign_exchange/calculator.h"
#include "domain/products/foreign_exchange_policy.h"
#include "support/memory.h"
#include "support/sort.h"
#include "support/text.h"

void foreign_exchange_validate(const ProductRequest *request, Errors *errors)
{
    errors->count = 0;
    if (id_is_none(request->customer_id)) {
        errors_add(errors, "customer.required", "A customer is required.");
    }

    if (request->amount <= 0) {
        errors_add(errors, "amount.positive", "The amount must be positive.");
    }

    if (request->amount > FOREIGN_EXCHANGE_MAX_AMOUNT) {
        errors_add(errors, "amount.max", "The amount may not exceed %" PRId64 ".", FOREIGN_EXCHANGE_MAX_AMOUNT / 100);
    }

    if (request->term_months < FOREIGN_EXCHANGE_MIN_TERM || request->term_months > FOREIGN_EXCHANGE_MAX_TERM) {
        errors_add(errors, "term.range", "The term must be %d to %d months.", FOREIGN_EXCHANGE_MIN_TERM, FOREIGN_EXCHANGE_MAX_TERM);
    }

    if (!is_supported_currency(request->currency)) {
        errors_add(errors, "currency.unsupported", "The currency is not supported.");
    }

    if (text_length(request->purpose) > 200) {
        errors_add(errors, "purpose.length", "The purpose is too long.");
    }
}

static ShortText term_text(int months)
{
    ShortText term;
    if (months == 0) {
        snprintf(term.text, sizeof term.text, "open-ended");
    } else if (months == 1) {
        snprintf(term.text, sizeof term.text, "1 month");
    } else if (months < 12) {
        snprintf(term.text, sizeof term.text, "%d months", months);
    } else if (months % 12 == 0) {
        snprintf(term.text, sizeof term.text, "%d years", months / 12);
    } else {
        snprintf(term.text, sizeof term.text, "%d years %d months", months / 12, months % 12);
    }

    return term;
}

static const char *status_text(const ProductContract *contract, Date today)
{
    if (contract_is_active_on(contract, today)) {
        return "active";
    }

    if (today < contract->starts_on) {
        return "pending";
    }

    return "ended";
}

ContractView foreign_exchange_to_view(const ProductContract *contract, Date today)
{
    ContractView view = {
        .amount = amount_grouped(contract->amount),
        .rate = rate_percent(contract->rate),
        .term = term_text(contract->term_months),
        .status = status_text(contract, today),
    };
    snprintf(view.reference.text, sizeof view.reference.text, "%s-%.8s", FOREIGN_EXCHANGE_CODE, id_short_text(contract->id).text);
    snprintf(view.tier.text, sizeof view.tier.text, "%s", tier_name(contract->tier));
    view.tier.text[0] = (char)tolower((unsigned char)view.tier.text[0]);
    return view;
}

static int compare_for_views(const void *left, const void *right)
{
    const ProductContract *a = left;
    const ProductContract *b = right;
    int amounts = compare_numbers(b->amount, a->amount);
    return amounts != 0 ? amounts : compare_numbers(a->starts_on, b->starts_on);
}

ContractView *foreign_exchange_to_views(const ProductContract *contracts, size_t count, Date today)
{
    ProductContract *ordered = allocate(count, sizeof *ordered);
    memcpy(ordered, contracts, count * sizeof *ordered);
    stable_sort(ordered, count, sizeof *ordered, compare_for_views);

    ContractView *views = allocate(count, sizeof *views);
    for (size_t i = 0; i < count; i++) {
        views[i] = foreign_exchange_to_view(&ordered[i], today);
    }

    free(ordered);
    return views;
}

static RiskSignals read_signals(const ProductService *service, const Customer *customer, Amount amount, Date today)
{
    AccountList held = account_repository_by_customer(service->accounts, customer->id);
    int64_t age_days = 0;
    for (size_t i = 0; i < held.count; i++) {
        age_days = largest_of(age_days, today - held.items[i].account->opened_on);
    }

    free(held.items);
    return (RiskSignals){
        .amount = amount,
        .country_mismatch = strcmp(customer->country, "NL") != 0,
        .new_device = held.count == 0,
        .recent_attempts = 0,
        .account_age_days = (int)age_days,
    };
}

Status foreign_exchange_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors)
{
    foreign_exchange_validate(request, errors);
    if (errors->count > 0) {
        return BANK_REFUSED;
    }

    Customer customer;
    if (!customer_repository_get(service->customers, request->customer_id, &customer)) {
        return refuse_not_found(errors, "customer");
    }

    Date today = clock_today(service->clock);
    if (!foreign_exchange_is_eligible(&customer, today)) {
        return refuse(errors, "customer.notEligible", "The customer may not hold this product.");
    }

    ProductTier tier = foreign_exchange_tier_for(&customer, request->amount);
    bool review = foreign_exchange_needs_manual_review(&customer, request->amount);
    RiskSignals signals = read_signals(service, &customer, request->amount, today);
    int score = foreign_exchange_score(&signals);
    Decision decision = foreign_exchange_decide(score);
    if (decision == DECISION_BLOCK) {
        return refuse(errors, "risk.blocked", "Blocked with a score of %d.", score);
    }

    Rate rate = score * (RATE_SCALE / 100);
    Amount fee = foreign_exchange_fee(request->amount, strcmp(customer.country, "NL") != 0);
    review = review || decision == DECISION_REVIEW;
    *quote = (Quote){customer.id, request->amount, request->term_months, rate, fee, tier, review};
    return BANK_OK;
}

// Books an amount, a debit up to what is available, and gives what was booked.
static Status post(const ProductService *service, Account *account, Amount amount, EntryKind kind, const char *description, Amount *booked)
{
    bool is_credit = kind == KIND_DEPOSIT || kind == KIND_INTEREST || kind == KIND_TRANSFER_IN;
    *booked = 0;
    if (!is_credit) {
        amount = smallest_of(amount, account_available(account));
    }

    if (amount <= 0) {
        return BANK_OK;
    }

    Status status = is_credit ? account_credit(account, amount) : account_debit(account, amount);
    if (status != BANK_OK) {
        return status;
    }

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
    *booked = amount;
    return BANK_OK;
}

Status foreign_exchange_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors)
{
    Quote quote;
    Status status = foreign_exchange_quote(service, request, &quote, errors);
    if (status != BANK_OK) {
        return status;
    }

    if (quote.manual_review) {
        return refuse(errors, "review.required", "The request needs a manual review.");
    }

    Date today = clock_today(service->clock);
    Account opened = account_new(id_new(), request->customer_id, FOREIGN_EXCHANGE_CODE, request->currency, today, 0);
    Account *account = account_repository_add(service->accounts, &opened);
    Amount booked;
    status = post(service, account, request->amount, KIND_DEPOSIT, "Funding", &booked);
    if (status != BANK_OK) {
        return status;
    }

    status = post(service, account, quote.monthly_amount, KIND_FEE, "Set-up charge", &booked);
    if (status != BANK_OK) {
        return status;
    }

    *contract = (ProductContract){
        .id = id_new(),
        .customer_id = request->customer_id,
        .account_id = account->id,
        .product = FOREIGN_EXCHANGE_CODE,
        .amount = request->amount,
        .term_months = request->term_months,
        .rate = quote.rate,
        .tier = quote.tier,
        .starts_on = today,
    };
    contract_repository_add(service->contracts, contract);
    NotificationValues values = {amount_text(request->amount), rate_percent(quote.rate), tier_name(quote.tier)};
    notifications_send(service->notifications, request->customer_id, FOREIGN_EXCHANGE_CODE ".opened", &values);
    return BANK_OK;
}

Amount foreign_exchange_portfolio(const ProductService *service)
{
    Date today = clock_today(service->clock);
    ContractList contracts = contract_repository_all(service->contracts);
    Amount total = 0;
    for (size_t i = 0; i < contracts.count; i++) {
        if (contract_is_active_on(&contracts.items[i], today)) {
            total += contracts.items[i].amount;
        }
    }

    free(contracts.items);
    return total;
}

TierMix foreign_exchange_tier_mix(const ProductService *service)
{
    ContractList contracts = contract_repository_all(service->contracts);
    TierMix mix = {0};
    for (size_t i = 0; i < contracts.count; i++) {
        mix.count[contracts.items[i].tier]++;
    }

    free(contracts.items);
    return mix;
}

static int compare_starts(const void *left, const void *right)
{
    return compare_numbers(((const ProductContract *)left)->starts_on, ((const ProductContract *)right)->starts_on);
}

static Amount volume_of(const ProductService *service, Id account_id)
{
    LedgerEntryList entries = ledger_for_account(service->ledger, account_id);
    Amount volume = 0;
    for (size_t i = 0; i < entries.count; i++) {
        const LedgerEntry *entry = &entries.items[i];
        if (!ledger_entry_is_credit(entry) && entry->kind != KIND_FEE) {
            volume += entry->amount;
        }
    }

    free(entries.items);
    return volume;
}

// Books the month of one contract and adds it to the result.
static Status close_month(const ProductService *service, Account *account, MonthEndResult *result)
{
    Amount volume = volume_of(service, account->id);
    Amount fee = foreign_exchange_fee(volume, false);
    if (volume > 0) {
        Amount booked;
        Status status = post(service, account, fee, KIND_FEE, "Monthly service charge", &booked);
        if (status != BANK_OK) {
            return status;
        }

        result->charged += booked;
    }

    return BANK_OK;
}

Status foreign_exchange_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result)
{
    ContractList contracts = contract_repository_all(service->contracts);
    stable_sort(contracts.items, contracts.count, sizeof *contracts.items, compare_starts);

    *result = (MonthEndResult){.product = FOREIGN_EXCHANGE_CODE};
    Status status = BANK_OK;
    for (size_t i = 0; i < contracts.count && status == BANK_OK; i++) {
        const ProductContract *contract = &contracts.items[i];
        if (!contract_is_active_on(contract, month_end)) {
            continue;
        }

        Account *account = account_repository_get(service->accounts, contract->account_id);
        if (account == NULL || account->status != ACCOUNT_OPEN) {
            continue;
        }

        result->contracts++;
        status = close_month(service, account, result);
    }

    free(contracts.items);
    return status;
}
