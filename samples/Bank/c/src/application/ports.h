#ifndef APPLICATION_PORTS_H
#define APPLICATION_PORTS_H

#include <stdbool.h>
#include <stddef.h>

#include "domain/account.h"
#include "domain/customer.h"

// What the services need from the infrastructure, which implements these functions over types only it knows.
//
// A list is an array the caller frees with free(list.items). What its items point to belongs to the repository.

typedef struct Clock Clock;
typedef struct CustomerRepository CustomerRepository;
typedef struct AccountRepository AccountRepository;
typedef struct Ledger Ledger;
typedef struct ContractRepository ContractRepository;
typedef struct NotificationSender NotificationSender;

typedef struct {
    Customer *items;
    size_t count;
} CustomerList;

// An account under its id. The repository owns the account, which stays at its address.
typedef struct {
    Id id;
    Account *account;
} AccountRow;

typedef struct {
    AccountRow *items;
    size_t count;
} AccountList;

typedef struct {
    LedgerEntry *items;
    size_t count;
} LedgerEntryList;

// A product held by a customer, kept by the product's own repository. The product code is a constant.
typedef struct {
    Id id;
    Id customer_id;
    Id account_id;
    const char *product;
    Amount amount;
    int term_months;
    Rate rate;
    ProductTier tier;
    Date starts_on;
} ProductContract;

typedef struct {
    ProductContract *items;
    size_t count;
} ContractList;

// What a customer is told about a new contract.
typedef struct {
    ShortText amount;
    ShortText rate;
    const char *tier;
} NotificationValues;

Moment clock_now(const Clock *clock);

// The day on the clock, in UTC.
Date clock_today(const Clock *clock);

// Copies a customer out; false when there is none with the id.
bool customer_repository_get(const CustomerRepository *customers, Id id, Customer *customer);
void customer_repository_add(CustomerRepository *customers, const Customer *customer);
void customer_repository_update(CustomerRepository *customers, const Customer *customer);
CustomerList customer_repository_all(const CustomerRepository *customers);

// The account with an id, or NULL.
Account *account_repository_get(const AccountRepository *accounts, Id id);

// Keeps a copy of a new account, and returns that.
Account *account_repository_add(AccountRepository *accounts, const Account *account);
AccountList account_repository_by_customer(const AccountRepository *accounts, Id customer_id);
AccountList account_repository_all(const AccountRepository *accounts);

void ledger_post(Ledger *ledger, const LedgerEntry *entry);

// Lists the bookings of an account, the oldest first.
LedgerEntryList ledger_for_account(const Ledger *ledger, Id account_id);

const char *contract_repository_product(const ContractRepository *contracts);
void contract_repository_add(ContractRepository *contracts, const ProductContract *contract);
ContractList contract_repository_all(const ContractRepository *contracts);
ContractList contract_repository_by_customer(const ContractRepository *contracts, Id customer_id);

void notifications_send(NotificationSender *notifications, Id customer_id, const char *template_name, const NotificationValues *values);

// Quotes what one unit of a currency is worth in another, to 6 decimals; false without a rate.
bool exchange_rate(const char *from, const char *to, Rate *rate);

#endif
