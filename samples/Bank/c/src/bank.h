#ifndef BANK_H
#define BANK_H

#include "application/accounts.h"
#include "application/customers.h"
#include "application/month_end.h"
#include "application/product.h"
#include "application/reporting.h"
#include "application/statements.h"
#include "application/transfers.h"
#include "infrastructure/stores.h"

#define BANK_PRODUCTS 12

// Every service, over one set of stores, which the bank owns.
typedef struct {
    Clock clock;
    CustomerRepository *customers;
    AccountRepository *accounts;
    Ledger *ledger;
    NotificationSender notifications;
    ContractRepository *contracts[BANK_PRODUCTS];

    AccountService account_service;
    TransferService transfer_service;
    StatementService statement_service;
    CustomerService customer_service;
    ReportingService reporting_service;
    MonthEndProcessor month_end;
    MonthEndParticipant participants[BANK_PRODUCTS];

    ProductService savings;
    ProductService checking;
    ProductService term_deposit;
    ProductService rewards;
    ProductService mortgage;
    ProductService personal_loan;
    ProductService car_loan;
    ProductService credit_card;
    ProductService payments;
    ProductService fraud;
    ProductService foreign_exchange;
    ProductService compliance;
} Bank;

// Makes a bank with empty stores. Free it with bank_free; it stays at its address, because its services point into it.
Bank *bank_new(Options options);

void bank_free(Bank *bank);

#endif
