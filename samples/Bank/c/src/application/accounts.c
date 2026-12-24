#include "application/accounts.h"

#include <stdlib.h>
#include <string.h>

#include "support/memory.h"
#include "support/sort.h"

static void post(const AccountService *service, const Account *account, Amount amount, EntryKind kind, const char *description)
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

Status accounts_open(const AccountService *service, Id customer_id, const char *product, const char *currency, Amount overdraft, Account **account, Errors *errors)
{
    Customer customer;
    if (!customer_repository_get(service->customers, customer_id, &customer)) {
        return refuse_not_found(errors, "customer");
    }

    if (!is_supported_currency(currency)) {
        return refuse(errors, "currency.unsupported", "%s is not supported.", currency);
    }

    Date today = clock_today(service->clock);
    if (overdraft > 0 && (customer.risk >= RISK_HIGH || !customer_is_adult_on(&customer, today))) {
        return refuse(errors, "overdraft.notAllowed", "No overdraft for this customer.");
    }

    AccountList held = account_repository_by_customer(service->accounts, customer_id);
    int open = 0;
    for (size_t i = 0; i < held.count; i++) {
        if (held.items[i].account->status != ACCOUNT_CLOSED) {
            open++;
        }
    }

    free(held.items);
    if (open >= MAX_OPEN_ACCOUNTS) {
        return refuse(errors, "account.tooMany", "A customer may hold at most %d open accounts.", MAX_OPEN_ACCOUNTS);
    }

    Account opened = account_new(id_new(), customer_id, product, currency, today, overdraft);
    *account = account_repository_add(service->accounts, &opened);
    return BANK_OK;
}

Status accounts_deposit(const AccountService *service, Id account_id, Amount amount, const char *description, Amount *balance, Errors *errors)
{
    if (amount <= 0) {
        return refuse(errors, "amount.positive", "The amount must be positive.");
    }

    Account *account = account_repository_get(service->accounts, account_id);
    if (account == NULL) {
        return refuse_not_found(errors, "account");
    }

    if (account->status != ACCOUNT_OPEN) {
        return refuse(errors, "account.notOpen", "The account is %s.", account_status_name(account->status));
    }

    Status status = account_credit(account, amount);
    if (status != BANK_OK) {
        return status;
    }

    post(service, account, amount, KIND_DEPOSIT, description);
    *balance = account->balance;
    return BANK_OK;
}

static Amount withdrawn_on(const AccountService *service, Id account_id, Date day)
{
    LedgerEntryList entries = ledger_for_account(service->ledger, account_id);
    Amount withdrawn = 0;
    for (size_t i = 0; i < entries.count; i++) {
        if (entries.items[i].kind == KIND_WITHDRAWAL && date_of(entries.items[i].booked_at) == day) {
            withdrawn += entries.items[i].amount;
        }
    }

    free(entries.items);
    return withdrawn;
}

Status accounts_withdraw(const AccountService *service, Id account_id, Amount amount, const char *description, Amount *balance, Errors *errors)
{
    if (amount <= 0) {
        return refuse(errors, "amount.positive", "The amount must be positive.");
    }

    Account *account = account_repository_get(service->accounts, account_id);
    if (account == NULL) {
        return refuse_not_found(errors, "account");
    }

    if (account->status != ACCOUNT_OPEN) {
        return refuse(errors, "account.notOpen", "The account is %s.", account_status_name(account->status));
    }

    Amount withdrawn = withdrawn_on(service, account_id, clock_today(service->clock));
    if (withdrawn + amount > DAILY_WITHDRAWAL_LIMIT) {
        return refuse(errors, "limit.daily", "The daily limit of %s would be exceeded.", amount_text(DAILY_WITHDRAWAL_LIMIT).text);
    }

    if (amount > account_available(account)) {
        return refuse(errors, "funds.insufficient", "Only %s is available.", amount_text(account_available(account)).text);
    }

    Status status = account_debit(account, amount);
    if (status != BANK_OK) {
        return status;
    }

    post(service, account, amount, KIND_WITHDRAWAL, description);
    *balance = account->balance;
    return BANK_OK;
}

static int compare_summaries(const void *left, const void *right)
{
    const AccountSummary *a = left;
    const AccountSummary *b = right;
    int products = strcmp(a->product, b->product);
    return products != 0 ? products : compare_numbers(b->balance, a->balance);
}

AccountSummaryList accounts_summaries(const AccountService *service, Id customer_id)
{
    AccountList held = account_repository_by_customer(service->accounts, customer_id);
    AccountSummaryList summaries = {.items = allocate(held.count, sizeof *summaries.items)};
    for (size_t i = 0; i < held.count; i++) {
        const Account *account = held.items[i].account;
        if (account->status != ACCOUNT_CLOSED) {
            AccountSummary *summary = &summaries.items[summaries.count++];
            summary->id = account->id;
            strcpy(summary->product, account->product);
            strcpy(summary->currency, account->currency);
            summary->balance = account->balance;
            summary->available = account_available(account);
            summary->status = account->status;
        }
    }

    free(held.items);
    stable_sort(summaries.items, summaries.count, sizeof *summaries.items, compare_summaries);
    return summaries;
}

Status accounts_close(const AccountService *service, Id account_id, Errors *errors)
{
    Account *account = account_repository_get(service->accounts, account_id);
    if (account == NULL) {
        return refuse_not_found(errors, "account");
    }

    if (account->balance != 0) {
        return refuse(errors, "account.notEmpty", "Empty the account before closing it.");
    }

    return account_close(account);
}
