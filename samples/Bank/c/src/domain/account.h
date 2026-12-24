#ifndef DOMAIN_ACCOUNT_H
#define DOMAIN_ACCOUNT_H

#include <stdbool.h>

#include "domain/amount.h"
#include "domain/currencies.h"
#include "domain/date.h"
#include "domain/status.h"
#include "support/id.h"

// Whether an account takes bookings.
typedef enum {
    ACCOUNT_OPEN,
    ACCOUNT_FROZEN,
    ACCOUNT_CLOSED,
} AccountStatus;

const char *account_status_name(AccountStatus status);

// The reason of a booking.
typedef enum {
    KIND_DEPOSIT,
    KIND_WITHDRAWAL,
    KIND_TRANSFER_IN,
    KIND_TRANSFER_OUT,
    KIND_INTEREST,
    KIND_FEE,
    KIND_PAYMENT,
    KIND_COUNT,
} EntryKind;

// One booking on an account. The ledger keeps its own copy of the description.
typedef struct {
    Id id;
    Id account_id;
    Amount amount;
    char currency[CURRENCY_SIZE];
    EntryKind kind;
    Moment booked_at;
    const char *description;
} LedgerEntry;

// Whether the booking adds to the balance.
bool ledger_entry_is_credit(const LedgerEntry *entry);

// The change of the balance.
Amount ledger_entry_signed_amount(const LedgerEntry *entry);

#define PRODUCT_SIZE 16

// An account, with its balance and status. Only the functions below change those.
typedef struct {
    Id id;
    Id customer_id;
    char product[PRODUCT_SIZE];
    char currency[CURRENCY_SIZE];
    Date opened_on;
    Amount overdraft_limit;
    Amount balance;
    AccountStatus status;
} Account;

// Makes an empty account that is open.
Account account_new(Id id, Id customer_id, const char *product, const char *currency, Date opened_on, Amount overdraft_limit);

// What can be debited.
Amount account_available(const Account *account);

// Adds to the balance.
Status account_credit(Account *account, Amount amount);

// Takes off the balance, down to the overdraft limit.
Status account_debit(Account *account, Amount amount);

// Stops bookings.
Status account_freeze(Account *account);

// Allows bookings again.
void account_unfreeze(Account *account);

// Closes an empty account.
Status account_close(Account *account);

// Sets another overdraft limit.
Status account_change_overdraft(Account *account, Amount limit);

#endif
