#include "domain/account.h"

#include <stdio.h>

const char *account_status_name(AccountStatus status)
{
    static const char *const names[] = {"Open", "Frozen", "Closed"};
    return names[status];
}

bool ledger_entry_is_credit(const LedgerEntry *entry)
{
    return entry->kind == KIND_DEPOSIT || entry->kind == KIND_TRANSFER_IN || entry->kind == KIND_INTEREST;
}

Amount ledger_entry_signed_amount(const LedgerEntry *entry)
{
    if (ledger_entry_is_credit(entry)) {
        return entry->amount;
    }

    return -entry->amount;
}

static Status ensure_open(const Account *account)
{
    if (account->status != ACCOUNT_OPEN) {
        return BANK_ACCOUNT_NOT_OPEN;
    }

    return BANK_OK;
}

Account account_new(Id id, Id customer_id, const char *product, const char *currency, Date opened_on, Amount overdraft_limit)
{
    Account account = {.id = id, .customer_id = customer_id, .opened_on = opened_on, .overdraft_limit = overdraft_limit};
    snprintf(account.product, sizeof account.product, "%s", product);
    snprintf(account.currency, sizeof account.currency, "%s", currency);
    return account;
}

Amount account_available(const Account *account)
{
    return account->balance + account->overdraft_limit;
}

Status account_credit(Account *account, Amount amount)
{
    Status status = ensure_open(account);
    if (status != BANK_OK) {
        return status;
    }

    if (amount <= 0) {
        return BANK_CREDIT_NOT_POSITIVE;
    }

    account->balance += amount;
    return BANK_OK;
}

Status account_debit(Account *account, Amount amount)
{
    Status status = ensure_open(account);
    if (status != BANK_OK) {
        return status;
    }

    if (amount <= 0) {
        return BANK_DEBIT_NOT_POSITIVE;
    }

    if (amount > account_available(account)) {
        return BANK_INSUFFICIENT_FUNDS;
    }

    account->balance -= amount;
    return BANK_OK;
}

Status account_freeze(Account *account)
{
    if (account->status == ACCOUNT_CLOSED) {
        return BANK_ACCOUNT_NOT_OPEN;
    }

    account->status = ACCOUNT_FROZEN;
    return BANK_OK;
}

void account_unfreeze(Account *account)
{
    if (account->status == ACCOUNT_FROZEN) {
        account->status = ACCOUNT_OPEN;
    }
}

Status account_close(Account *account)
{
    if (account->balance != 0) {
        return BANK_BALANCE_NOT_ZERO;
    }

    account->status = ACCOUNT_CLOSED;
    return BANK_OK;
}

Status account_change_overdraft(Account *account, Amount limit)
{
    if (limit < 0) {
        return BANK_NEGATIVE_OVERDRAFT;
    }

    if (account->balance < -limit) {
        return BANK_BELOW_OVERDRAFT;
    }

    account->overdraft_limit = limit;
    return BANK_OK;
}
