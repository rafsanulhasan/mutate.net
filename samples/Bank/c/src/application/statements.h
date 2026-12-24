#ifndef APPLICATION_STATEMENTS_H
#define APPLICATION_STATEMENTS_H

#include "application/ports.h"

// Builds monthly statements from the ledger. It owns none of its stores.
typedef struct {
    AccountRepository *accounts;
    Ledger *ledger;
} StatementService;

// One booking on a statement, with the balance after it. The ledger owns the description.
typedef struct {
    Date date;
    const char *description;
    Amount amount;
    Amount balance;
} StatementLine;

// One month of an account. Free it with statement_free, before the ledger.
typedef struct {
    Id account_id;
    int year;
    int month;
    Amount opening;
    Amount closing;
    Amount credits;
    Amount debits;
    Amount by_kind[KIND_COUNT];
    StatementLine *lines;
    size_t line_count;
} Statement;

// Makes the statement of an account for a month, 1 to 12.
Status statements_build(const StatementService *service, Id account_id, int year, int month, Statement *statement, Errors *errors);

// Writes a statement as text; the caller frees it.
char *statement_render(const Statement *statement);

void statement_free(Statement *statement);

#endif
