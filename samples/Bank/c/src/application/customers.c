#include "application/customers.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "support/text.h"

static bool is_country_code(const char *country)
{
    return strlen(country) == 2 && country[0] >= 'A' && country[0] <= 'Z' && country[1] >= 'A' && country[1] <= 'Z';
}

static bool is_sanctioned(const char *country)
{
    return strcmp(country, "XX") == 0 || strcmp(country, "ZZ") == 0;
}

void customers_validate(const RegisterCustomer *request, Errors *errors)
{
    errors->count = 0;
    if (text_is_blank(request->name)) {
        errors_add(errors, "name.required", "A name is required.");
    }

    if (text_length(request->name) > 100) {
        errors_add(errors, "name.length", "The name is too long.");
    }

    if (!is_country_code(request->country)) {
        errors_add(errors, "country.format", "Use a two-letter country code.");
    }

    if (is_sanctioned(request->country)) {
        errors_add(errors, "country.sanctioned", "The bank does not serve this country.");
    }

    if (request->monthly_income < 0) {
        errors_add(errors, "income.negative", "The income cannot be negative.");
    }

    if (date_parts(request->date_of_birth).year < 1900) {
        errors_add(errors, "dob.range", "The date of birth is not plausible.");
    }
}

Status customers_register(const CustomerService *service, const RegisterCustomer *request, Customer *customer, Errors *errors)
{
    customers_validate(request, errors);
    if (errors->count > 0) {
        return BANK_REFUSED;
    }

    if (request->date_of_birth > clock_today(service->clock)) {
        return refuse(errors, "dob.future", "The date of birth is in the future.");
    }

    *customer = (Customer){
        .id = id_new(),
        .date_of_birth = request->date_of_birth,
        .risk = customers_initial_risk(request),
        .segment = request->segment,
        .monthly_income = request->monthly_income,
    };
    text_trim(customer->name, sizeof customer->name, request->name);
    snprintf(customer->country, sizeof customer->country, "%s", request->country);
    customer_repository_add(service->customers, customer);
    return BANK_OK;
}

static bool is_home_market(const char *country)
{
    static const char *const home[] = {"NL", "BE", "DE", "LU"};
    for (size_t i = 0; i < sizeof home / sizeof home[0]; i++) {
        if (strcmp(home[i], country) == 0) {
            return true;
        }
    }

    return false;
}

RiskRating customers_initial_risk(const RegisterCustomer *request)
{
    int points = 0;
    if (!is_home_market(request->country)) {
        points += 2;
    }

    if (request->segment == SEGMENT_BUSINESS) {
        points++;
    }

    if (request->monthly_income == 0) {
        points++;
    } else if (request->monthly_income > WHOLE(50000)) {
        points += 2;
    }

    switch (points) {
    case 0:
        return RISK_LOW;
    case 1:
    case 2:
        return RISK_MEDIUM;
    default:
        return RISK_HIGH;
    }
}

Status customers_review_risk(const CustomerService *service, Id customer_id, Customer *customer, Errors *errors)
{
    if (!customer_repository_get(service->customers, customer_id, customer)) {
        return refuse_not_found(errors, "customer");
    }

    AccountList held = account_repository_by_customer(service->accounts, customer_id);
    Amount overdrawn = 0;
    for (size_t i = 0; i < held.count; i++) {
        if (held.items[i].account->balance < 0) {
            overdrawn += -held.items[i].account->balance;
        }
    }

    if (overdrawn > customer->monthly_income * 3 && customer->risk < RISK_HIGH) {
        customer->risk++;
    } else if (overdrawn == 0 && held.count >= 2 && customer->risk == RISK_MEDIUM) {
        customer->risk = RISK_LOW;
    }

    free(held.items);
    customer_repository_update(service->customers, customer);
    return BANK_OK;
}
