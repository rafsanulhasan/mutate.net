#ifndef APPLICATION_ACCOUNTS_H
#define APPLICATION_ACCOUNTS_H

#include "application/ports.h"

// The most a customer takes off an account in a day.
#define DAILY_WITHDRAWAL_LIMIT WHOLE(5000)

#define MAX_OPEN_ACCOUNTS 10

// Opens accounts and books deposits and withdrawals. It owns none of its stores.
typedef struct {
    CustomerRepository *customers;
    AccountRepository *accounts;
    Ledger *ledger;
    const Clock *clock;
} AccountService;

// An account as its holder sees it.
typedef struct {
    Id id;
    char product[PRODUCT_SIZE];
    char currency[CURRENCY_SIZE];
    Amount balance;
    Amount available;
    AccountStatus status;
} AccountSummary;

typedef struct {
    AccountSummary *items;
    size_t count;
} AccountSummaryList;

// Opens an account for a customer. The repository owns it.
Status accounts_open(const AccountService *service, Id customer_id, const char *product, const char *currency, Amount overdraft, Account **account, Errors *errors);

// Adds to an account and gives the new balance.
Status accounts_deposit(const AccountService *service, Id account_id, Amount amount, const char *description, Amount *balance, Errors *errors);

// Takes off an account, within the daily limit, and gives the new balance.
Status accounts_withdraw(const AccountService *service, Id account_id, Amount amount, const char *description, Amount *balance, Errors *errors);

// Lists the accounts of a customer that are not closed, by product and then the highest balance first. The caller frees
// the items.
AccountSummaryList accounts_summaries(const AccountService *service, Id customer_id);

// Closes an empty account.
Status accounts_close(const AccountService *service, Id account_id, Errors *errors);

#endif
