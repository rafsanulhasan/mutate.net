#ifndef DOMAIN_STATUS_H
#define DOMAIN_STATUS_H

#include <stdbool.h>
#include <stddef.h>

// Whether a call worked. Results are only set on BANK_OK.
typedef enum {
    BANK_OK,
    // The request was refused; Errors tells why.
    BANK_REFUSED,
    BANK_CURRENCY_MISMATCH,
    BANK_CREDIT_NOT_POSITIVE,
    BANK_DEBIT_NOT_POSITIVE,
    BANK_INSUFFICIENT_FUNDS,
    BANK_ACCOUNT_NOT_OPEN,
    BANK_BALANCE_NOT_ZERO,
    BANK_NEGATIVE_OVERDRAFT,
    BANK_BELOW_OVERDRAFT,
    BANK_NOT_LAST_DAY,
    BANK_COUNT_NOT_POSITIVE,
} Status;

// A validation or business error, by code.
typedef struct {
    char code[32];
    char message[120];
} Error;

#define MAX_ERRORS 8

// Every rule a request breaks. Start with {0}; it holds no memory of its own.
typedef struct {
    Error items[MAX_ERRORS];
    size_t count;
} Errors;

// Adds an error to the list.
#if defined(__GNUC__)
__attribute__((format(printf, 3, 4)))
#endif
void errors_add(Errors *errors, const char *code, const char *format, ...);

// Makes this the only error, and returns BANK_REFUSED.
#if defined(__GNUC__)
__attribute__((format(printf, 3, 4)))
#endif
Status refuse(Errors *errors, const char *code, const char *format, ...);

// Refuses because something was not found.
Status refuse_not_found(Errors *errors, const char *what);

// Whether the list holds an error with a code.
bool errors_have_code(const Errors *errors, const char *code);

#endif
