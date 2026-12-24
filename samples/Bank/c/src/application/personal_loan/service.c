#include "application/personal_loan/service.h"

#include <ctype.h>
#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "application/personal_loan/calculator.h"
#include "domain/products/personal_loan_policy.h"
#include "support/memory.h"
#include "support/sort.h"
#include "support/text.h"

void personal_loan_validate(const ProductRequest *request, Errors *errors)
{
    errors->count = 0;
    if (id_is_none(request->customer_id)) {
        errors_add(errors, "customer.required", "A customer is required.");
    }

    if (request->amount <= 0) {
        errors_add(errors, "amount.positive", "The amount must be positive.");
    }

    if (request->amount > PERSONAL_LOAN_MAX_AMOUNT) {
        errors_add(errors, "amount.max", "The amount may not exceed %" PRId64 ".", PERSONAL_LOAN_MAX_AMOUNT / 100);
    }

    if (request->term_months < PERSONAL_LOAN_MIN_TERM || request->term_months > PERSONAL_LOAN_MAX_TERM) {
        errors_add(errors, "term.range", "The term must be %d to %d months.", PERSONAL_LOAN_MIN_TERM, PERSONAL_LOAN_MAX_TERM);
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

ContractView personal_loan_to_view(const ProductContract *contract, Date today)
{
    ContractView view = {
        .amount = amount_grouped(contract->amount),
        .rate = rate_percent(contract->rate),
        .term = term_text(contract->term_months),
        .status = status_text(contract, today),
    };
    snprintf(view.reference.text, sizeof view.reference.text, "%s-%.8s", PERSONAL_LOAN_CODE, id_short_text(contract->id).text);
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

ContractView *personal_loan_to_views(const ProductContract *contracts, size_t count, Date today)
{
    ProductContract *ordered = allocate(count, sizeof *ordered);
    memcpy(ordered, contracts, count * sizeof *ordered);
    stable_sort(ordered, count, sizeof *ordered, compare_for_views);

    ContractView *views = allocate(count, sizeof *views);
    for (size_t i = 0; i < count; i++) {
        views[i] = personal_loan_to_view(&ordered[i], today);
    }

    free(ordered);
    return views;
}

Status personal_loan_quote(const ProductService *service, const ProductRequest *request, Quote *quote, Errors *errors)
{
    personal_loan_validate(request, errors);
    if (errors->count > 0) {
        return BANK_REFUSED;
    }

    Customer customer;
    if (!customer_repository_get(service->customers, request->customer_id, &customer)) {
        return refuse_not_found(errors, "customer");
    }

    Date today = clock_today(service->clock);
    if (!personal_loan_is_eligible(&customer, today)) {
        return refuse(errors, "customer.notEligible", "The customer may not hold this product.");
    }

    ProductTier tier = personal_loan_tier_for(&customer, request->amount);
    bool review = personal_loan_needs_manual_review(&customer, request->amount);
    Rate apr = personal_loan_apr(customer.risk, request->term_months) - personal_loan_tier_discount(tier);
    Amount payment = personal_loan_monthly_payment(request->amount, request->term_months, apr);
    if (!personal_loan_is_affordable(payment, customer.monthly_income)) {
        return refuse(errors, "loan.unaffordable", "A payment of %s is too high for the income.", amount_text(payment).text);
    }

    *quote = (Quote){customer.id, request->amount, request->term_months, apr, payment, tier, review};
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

Status personal_loan_open(const ProductService *service, const ProductRequest *request, ProductContract *contract, Errors *errors)
{
    Quote quote;
    Status status = personal_loan_quote(service, request, &quote, errors);
    if (status != BANK_OK) {
        return status;
    }

    if (quote.manual_review) {
        return refuse(errors, "review.required", "The request needs a manual review.");
    }

    Date today = clock_today(service->clock);
    Account opened = account_new(id_new(), request->customer_id, PERSONAL_LOAN_CODE, request->currency, today, 0);
    Account *account = account_repository_add(service->accounts, &opened);
    Amount booked;
    status = account_change_overdraft(account, request->amount);
    if (status != BANK_OK) {
        return status;
    }

    status = post(service, account, request->amount, KIND_PAYMENT, "Loan disbursement", &booked);
    if (status != BANK_OK) {
        return status;
    }

    *contract = (ProductContract){
        .id = id_new(),
        .customer_id = request->customer_id,
        .account_id = account->id,
        .product = PERSONAL_LOAN_CODE,
        .amount = request->amount,
        .term_months = request->term_months,
        .rate = quote.rate,
        .tier = quote.tier,
        .starts_on = today,
    };
    contract_repository_add(service->contracts, contract);
    NotificationValues values = {amount_text(request->amount), rate_percent(quote.rate), tier_name(quote.tier)};
    notifications_send(service->notifications, request->customer_id, PERSONAL_LOAN_CODE ".opened", &values);
    return BANK_OK;
}

Amount personal_loan_portfolio(const ProductService *service)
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

TierMix personal_loan_tier_mix(const ProductService *service)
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

// Books the month of one contract and adds it to the result.
static Status close_month(const ProductService *service, const ProductContract *contract, Account *account, MonthEndResult *result)
{
    Amount payment = personal_loan_monthly_payment(contract->amount, contract->term_months, contract->rate);
    Amount debt = largest_of(0, -account->balance);
    Amount interest = div_round(debt * contract->rate, 12 * RATE_SCALE);
    Amount booked;
    Status status = post(service, account, payment, KIND_DEPOSIT, "Instalment received", &booked);
    if (status != BANK_OK) {
        return status;
    }

    result->credited += booked;
    status = post(service, account, interest, KIND_FEE, "Loan interest", &booked);
    if (status != BANK_OK) {
        return status;
    }

    result->charged += booked;
    return BANK_OK;
}

Status personal_loan_apply_month_end(const ProductService *service, Date month_end, MonthEndResult *result)
{
    ContractList contracts = contract_repository_all(service->contracts);
    stable_sort(contracts.items, contracts.count, sizeof *contracts.items, compare_starts);

    *result = (MonthEndResult){.product = PERSONAL_LOAN_CODE};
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
        status = close_month(service, contract, account, result);
    }

    free(contracts.items);
    return status;
}
