#include "bank_fixture.h"

#include <stdlib.h>
#include <string.h>

#include "application/payments/service.h"
#include "application/savings/service.h"
#include "check.h"
#include "product_desk.h"

static Bank *bank_with_latency(int milliseconds)
{
    return bank_new((Options){.latency_milliseconds = milliseconds, .fixed_now = TEST_NOW});
}

static Bank *seeded_bank_with_latency(int milliseconds)
{
    static const Segment segments[] = {SEGMENT_PREMIER, SEGMENT_RETAIL, SEGMENT_RETAIL};
    Bank *bank = bank_with_latency(milliseconds);
    for (int i = 0; i < 6; i++) {
        RegisterCustomer registration = default_registration();
        registration.segment = segments[i % 3];
        registration.monthly_income = WHOLE(3000) + i * WHOLE(500);
        Id customer_id = new_customer(bank, registration).id;

        ProductContract contract;
        Errors errors = {0};
        ProductRequest savings = {.customer_id = customer_id, .amount = WHOLE(1500) + i * WHOLE(1000), .currency = "EUR"};
        REQUIRE(savings_open(&bank->savings, &savings, &contract, &errors) == BANK_OK);
        ProductRequest payments = {.customer_id = customer_id, .amount = WHOLE(250), .currency = "EUR"};
        REQUIRE(payments_open(&bank->payments, &payments, &contract, &errors) == BANK_OK);
    }

    return bank;
}

Bank *seeded_bank(void)
{
    return seeded_bank_with_latency(0);
}

Bank *empty_bank(void)
{
    return bank_with_latency(0);
}

Bank *slow_bank(void)
{
    return bank_with_latency(12);
}

Bank *end_to_end_bank(void)
{
    return seeded_bank_with_latency(2);
}

RegisterCustomer default_registration(void)
{
    return (RegisterCustomer){
        .name = "Customer",
        .date_of_birth = date_new(1985, 3, 1),
        .country = "NL",
        .segment = SEGMENT_RETAIL,
        .monthly_income = WHOLE(4000),
    };
}

Customer new_customer(Bank *bank, RegisterCustomer registration)
{
    Customer customer;
    Errors errors = {0};
    REQUIRE(customers_register(&bank->customer_service, &registration, &customer, &errors) == BANK_OK);
    return customer;
}

Account *new_account(Bank *bank, Id customer_id, const char *currency, Amount deposit, Amount overdraft)
{
    Account *account;
    Errors errors = {0};
    REQUIRE(accounts_open(&bank->account_service, customer_id, "CUR", currency, overdraft, &account, &errors) == BANK_OK);
    if (deposit > 0) {
        Amount balance;
        REQUIRE(accounts_deposit(&bank->account_service, account->id, deposit, "salary", &balance, &errors) == BANK_OK);
    }

    return account;
}

Customer customer_with_every_product(Bank *bank)
{
    static const struct {
        const char *code;
        Amount amount;
        int term;
    } products[BANK_PRODUCTS] = {
        {"SAV7", WHOLE(2000), 0},
        {"CHE8", WHOLE(2000), 0},
        {"TER11", WHOLE(2000), 12},
        {"REW7", WHOLE(2000), 0},
        {"MOR8", WHOLE(2000), 60},
        {"PER12", WHOLE(2000), 36},
        {"CAR7", WHOLE(2000), 36},
        {"CRE10", WHOLE(2000), 36},
        {"PAY8", WHOLE(500), 0},
        {"FRA5", WHOLE(500), 0},
        {"FOR15", WHOLE(500), 0},
        {"COM10", WHOLE(500), 0},
    };
    RegisterCustomer registration = default_registration();
    registration.monthly_income = WHOLE(6000);
    Customer customer = new_customer(bank, registration);
    for (size_t i = 0; i < BANK_PRODUCTS; i++) {
        const ProductDesk *desk = desk_for(products[i].code);
        ProductRequest request = {customer.id, products[i].amount, products[i].term, "EUR", NULL};
        ProductContract contract;
        Errors errors = {0};
        REQUIRE(desk->open(service_of(desk, bank), &request, &contract, &errors) == BANK_OK);
    }

    return customer;
}

bool was_notified(const Bank *bank, Id customer_id, const char *template_name)
{
    for (size_t i = 0; i < bank->notifications.count; i++) {
        const Notification *sent = &bank->notifications.sent[i];
        if (id_equals(sent->customer_id, customer_id) && strcmp(sent->template_name, template_name) == 0) {
            return true;
        }
    }

    return false;
}

Amount ledger_total(const Bank *bank, Id account_id)
{
    LedgerEntryList entries = ledger_for_account(bank->ledger, account_id);
    Amount total = 0;
    for (size_t i = 0; i < entries.count; i++) {
        total += ledger_entry_signed_amount(&entries.items[i]);
    }

    free(entries.items);
    return total;
}
