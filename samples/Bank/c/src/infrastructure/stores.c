// For nanosleep.
#define _POSIX_C_SOURCE 200809L

#include "infrastructure/stores.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "support/memory.h"
#include "support/sort.h"

// An in-memory table with an optional simulated latency. Its items are structs that start with their id, and are listed
// in the order they were first put.
typedef struct {
    char *items;
    size_t count;
    size_t capacity;
    size_t item_size;
    int latency_milliseconds;
} Store;

typedef bool (*Matches)(const void *item, Id id);

static Store store_new(size_t item_size, Options options)
{
    return (Store){.item_size = item_size, .latency_milliseconds = options.latency_milliseconds};
}

static void delay(const Store *store)
{
    if (store->latency_milliseconds > 0) {
        struct timespec latency = {.tv_nsec = store->latency_milliseconds * 1000000L};
        nanosleep(&latency, NULL);
    }
}

static void *item_at(const Store *store, size_t index)
{
    return store->items + index * store->item_size;
}

static void *find(const Store *store, Id id)
{
    for (size_t i = 0; i < store->count; i++) {
        void *item = item_at(store, i);
        if (id_equals(*(const Id *)item, id)) {
            return item;
        }
    }

    return NULL;
}

static void *get(const Store *store, Id id)
{
    delay(store);
    return find(store, id);
}

static void put(Store *store, const void *item)
{
    delay(store);
    void *place = find(store, *(const Id *)item);
    if (place == NULL) {
        store->items = grow(store->items, store->count, &store->capacity, store->item_size);
        place = item_at(store, store->count++);
    }

    memcpy(place, item, store->item_size);
}

// Copies the items that match; the caller frees them.
static void *where(const Store *store, Matches matches, Id id, size_t *count)
{
    delay(store);
    char *found = allocate(store->count, store->item_size);
    *count = 0;
    for (size_t i = 0; i < store->count; i++) {
        const void *item = item_at(store, i);
        if (matches(item, id)) {
            memcpy(found + (*count)++ * store->item_size, item, store->item_size);
        }
    }

    return found;
}

static bool is_any(const void *item, Id id)
{
    (void)item;
    (void)id;
    return true;
}

static void *all(const Store *store, size_t *count)
{
    return where(store, is_any, (Id){0}, count);
}

struct CustomerRepository {
    Store store;
};

CustomerRepository *customer_repository_new(Options options)
{
    CustomerRepository *customers = allocate(1, sizeof *customers);
    customers->store = store_new(sizeof(Customer), options);
    return customers;
}

void customer_repository_free(CustomerRepository *customers)
{
    free(customers->store.items);
    free(customers);
}

bool customer_repository_get(const CustomerRepository *customers, Id id, Customer *customer)
{
    const Customer *found = get(&customers->store, id);
    if (found == NULL) {
        return false;
    }

    *customer = *found;
    return true;
}

void customer_repository_add(CustomerRepository *customers, const Customer *customer)
{
    put(&customers->store, customer);
}

void customer_repository_update(CustomerRepository *customers, const Customer *customer)
{
    put(&customers->store, customer);
}

CustomerList customer_repository_all(const CustomerRepository *customers)
{
    CustomerList list;
    list.items = all(&customers->store, &list.count);
    return list;
}

struct AccountRepository {
    Store store;
};

AccountRepository *account_repository_new(Options options)
{
    AccountRepository *accounts = allocate(1, sizeof *accounts);
    accounts->store = store_new(sizeof(AccountRow), options);
    return accounts;
}

void account_repository_free(AccountRepository *accounts)
{
    for (size_t i = 0; i < accounts->store.count; i++) {
        free(((AccountRow *)item_at(&accounts->store, i))->account);
    }

    free(accounts->store.items);
    free(accounts);
}

Account *account_repository_get(const AccountRepository *accounts, Id id)
{
    const AccountRow *row = get(&accounts->store, id);
    return row == NULL ? NULL : row->account;
}

Account *account_repository_add(AccountRepository *accounts, const Account *account)
{
    AccountRow row = {account->id, allocate(1, sizeof *account)};
    *row.account = *account;
    put(&accounts->store, &row);
    return row.account;
}

static bool account_is_of_customer(const void *item, Id id)
{
    return id_equals(((const AccountRow *)item)->account->customer_id, id);
}

AccountList account_repository_by_customer(const AccountRepository *accounts, Id customer_id)
{
    AccountList list;
    list.items = where(&accounts->store, account_is_of_customer, customer_id, &list.count);
    return list;
}

AccountList account_repository_all(const AccountRepository *accounts)
{
    AccountList list;
    list.items = all(&accounts->store, &list.count);
    return list;
}

struct Ledger {
    Store store;
};

Ledger *ledger_new(Options options)
{
    Ledger *ledger = allocate(1, sizeof *ledger);
    ledger->store = store_new(sizeof(LedgerEntry), options);
    return ledger;
}

void ledger_free(Ledger *ledger)
{
    for (size_t i = 0; i < ledger->store.count; i++) {
        free((char *)((LedgerEntry *)item_at(&ledger->store, i))->description);
    }

    free(ledger->store.items);
    free(ledger);
}

void ledger_post(Ledger *ledger, const LedgerEntry *entry)
{
    LedgerEntry kept = *entry;
    kept.description = copy_text(entry->description);
    put(&ledger->store, &kept);
}

static bool entry_is_on_account(const void *item, Id id)
{
    return id_equals(((const LedgerEntry *)item)->account_id, id);
}

static int compare_entries(const void *left, const void *right)
{
    return compare_numbers(((const LedgerEntry *)left)->booked_at, ((const LedgerEntry *)right)->booked_at);
}

LedgerEntryList ledger_for_account(const Ledger *ledger, Id account_id)
{
    LedgerEntryList list;
    list.items = where(&ledger->store, entry_is_on_account, account_id, &list.count);
    stable_sort(list.items, list.count, sizeof *list.items, compare_entries);
    return list;
}

struct ContractRepository {
    const char *product;
    Store store;
};

ContractRepository *contract_repository_new(const char *product, Options options)
{
    ContractRepository *contracts = allocate(1, sizeof *contracts);
    contracts->product = product;
    contracts->store = store_new(sizeof(ProductContract), options);
    return contracts;
}

void contract_repository_free(ContractRepository *contracts)
{
    free(contracts->store.items);
    free(contracts);
}

const char *contract_repository_product(const ContractRepository *contracts)
{
    return contracts->product;
}

void contract_repository_add(ContractRepository *contracts, const ProductContract *contract)
{
    put(&contracts->store, contract);
}

ContractList contract_repository_all(const ContractRepository *contracts)
{
    ContractList list;
    list.items = all(&contracts->store, &list.count);
    return list;
}

static bool contract_is_of_customer(const void *item, Id id)
{
    return id_equals(((const ProductContract *)item)->customer_id, id);
}

ContractList contract_repository_by_customer(const ContractRepository *contracts, Id customer_id)
{
    ContractList list;
    list.items = where(&contracts->store, contract_is_of_customer, customer_id, &list.count);
    return list;
}

void notifications_send(NotificationSender *notifications, Id customer_id, const char *template_name, const NotificationValues *values)
{
    notifications->sent = grow(notifications->sent, notifications->count, &notifications->capacity, sizeof *notifications->sent);
    Notification *notification = &notifications->sent[notifications->count++];
    notification->customer_id = customer_id;
    snprintf(notification->template_name, sizeof notification->template_name, "%s", template_name);
    notification->values = *values;
}

void notification_sender_free(NotificationSender *notifications)
{
    free(notifications->sent);
    *notifications = (NotificationSender){0};
}
