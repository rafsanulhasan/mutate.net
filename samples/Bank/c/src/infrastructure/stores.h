#ifndef INFRASTRUCTURE_STORES_H
#define INFRASTRUCTURE_STORES_H

#include "application/ports.h"

// The bank's data in memory, for use by one thread. Every *_new has a *_free, which also frees what the store holds.

typedef struct {
    // A delay on every repository call, standing in for a database round trip.
    int latency_milliseconds;

    // The fixed "now" of the clock; 0 uses the system clock.
    Moment fixed_now;
} Options;

struct Clock {
    Moment fixed_now;
};

// A message sent to a customer.
typedef struct {
    Id customer_id;
    char template_name[24];
    NotificationValues values;
} Notification;

// Keeps sent notifications, the oldest first, so tests and the back office can read them. Start with {0}.
struct NotificationSender {
    Notification *sent;
    size_t count;
    size_t capacity;
};

CustomerRepository *customer_repository_new(Options options);
void customer_repository_free(CustomerRepository *customers);

AccountRepository *account_repository_new(Options options);
void account_repository_free(AccountRepository *accounts);

Ledger *ledger_new(Options options);
void ledger_free(Ledger *ledger);

// Makes an empty repository for a product, whose code is not copied.
ContractRepository *contract_repository_new(const char *product, Options options);
void contract_repository_free(ContractRepository *contracts);

void notification_sender_free(NotificationSender *notifications);

#endif
