#ifndef APPLICATION_CUSTOMERS_H
#define APPLICATION_CUSTOMERS_H

#include "application/ports.h"

// Registers customers and keeps their risk rating. It owns none of its stores.
typedef struct {
    CustomerRepository *customers;
    AccountRepository *accounts;
    const Clock *clock;
} CustomerService;

// A request to become a customer.
typedef struct {
    const char *name;
    Date date_of_birth;
    const char *country;
    Segment segment;
    Amount monthly_income;
} RegisterCustomer;

// Lists every rule the registration breaks.
void customers_validate(const RegisterCustomer *request, Errors *errors);

// Stores a new customer with an initial risk rating.
Status customers_register(const CustomerService *service, const RegisterCustomer *request, Customer *customer, Errors *errors);

// Adds up points for the country, the segment and the income.
RiskRating customers_initial_risk(const RegisterCustomer *request);

// Raises the rating of deeply overdrawn customers and lowers that of customers in good standing.
Status customers_review_risk(const CustomerService *service, Id customer_id, Customer *customer, Errors *errors);

#endif
