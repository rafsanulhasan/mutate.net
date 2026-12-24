#ifndef APPLICATION_TRANSFERS_H
#define APPLICATION_TRANSFERS_H

#include "application/ports.h"

#define INSTANT_FEE 50          // 0.50
#define FOREIGN_FEE_RATE 2500   // 0.25 %
#define MINIMUM_FOREIGN_FEE WHOLE(2)
#define LARGE_TRANSFER WHOLE(15000)
#define MAX_REFERENCE_LENGTH 140

// Moves money between accounts, across currencies, with fees and limits. It owns none of its stores.
typedef struct {
    AccountRepository *accounts;
    CustomerRepository *customers;
    Ledger *ledger;
    const Clock *clock;
} TransferService;

// Asks to move an amount, in the currency of the account it leaves.
typedef struct {
    Id from;
    Id to;
    Amount amount;
    const char *reference;
    bool instant;
} TransferRequest;

// What a transfer booked.
typedef struct {
    Id id;
    Amount debited;
    Amount credited;
    Amount fee;
    Rate rate;
} Receipt;

// The result of one transfer of a batch: a receipt on BANK_OK, else the errors.
typedef struct {
    Status status;
    Receipt receipt;
    Errors errors;
} TransferOutcome;

// Moves an amount from one account to another.
Status transfers_transfer(const TransferService *service, const TransferRequest *request, Receipt *receipt, Errors *errors);

// Runs the instant transfers first, then the smallest first. Gives an outcome for each request, in the order they ran;
// the caller frees them.
TransferOutcome *transfers_batch(const TransferService *service, const TransferRequest *requests, size_t count);

#endif
