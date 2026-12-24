#ifndef BANK_FIXTURE_H
#define BANK_FIXTURE_H

#include "bank.h"

// Banks for tests, over the in-memory infrastructure. Free each with bank_free.

// The time on the clock of the bank.
#define TEST_NOW (date_start(date_new(2026, 6, 15)) + 10 * MILLISECONDS_PER_HOUR)

// Checks that a call was refused with a code.
#define CHECK_REFUSED(call, errors, code) (CHECK((call) == BANK_REFUSED), CHECK(errors_have_code(&(errors), code)))

// A bank with a small book of customers and products.
Bank *seeded_bank(void);

// A bank with nothing in it.
Bank *empty_bank(void);

// An empty bank with a database-like delay on every repository call.
Bank *slow_bank(void);

// A bank for tests that open every product: a book, and a short delay, as against a local database.
Bank *end_to_end_bank(void);

// A retail customer from NL, born in 1985 with an income of 4,000.00.
RegisterCustomer default_registration(void);

Customer new_customer(Bank *bank, RegisterCustomer registration);

// Opens a current account and deposits an amount, if any.
Account *new_account(Bank *bank, Id customer_id, const char *currency, Amount deposit, Amount overdraft);

// Registers a customer and opens every product.
Customer customer_with_every_product(Bank *bank);

// Whether a notification went to a customer.
bool was_notified(const Bank *bank, Id customer_id, const char *template_name);

// Adds up the bookings of an account.
Amount ledger_total(const Bank *bank, Id account_id);

#endif
