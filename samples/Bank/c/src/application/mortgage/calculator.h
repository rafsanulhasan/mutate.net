#ifndef APPLICATION_MORTGAGE_CALCULATOR_H
#define APPLICATION_MORTGAGE_CALCULATOR_H

#include "domain/amount.h"
#include "domain/customer.h"

// The pricing and affordability of the Mortgage product.

#define MORTGAGE_BASE_APR 39000 // 3.90 %
#define MORTGAGE_MIN_APR 25000 // 2.50 %
#define MORTGAGE_MAX_APR 90000 // 9.00 %
#define MORTGAGE_LONG_TERM_MONTHS 240
#define MORTGAGE_MAX_DEBT_RATIO 350000 // 35.00 %

// One month of a repayment schedule.
typedef struct {
    int month;
    Amount payment;
    Amount interest;
    Amount principal;
    Amount remaining;
} MortgageLine;

// Adds margins for the risk and a long term, within bounds.
Rate mortgage_apr(RiskRating risk, int months);

// The level payment that pays off the principal, rounded to cents.
Amount mortgage_monthly_payment(Amount principal, int months, Rate annual_rate);

// What the loan costs over its term.
Amount mortgage_total_interest(Amount principal, int months, Rate annual_rate);

// Compares the payment with the income.
bool mortgage_is_affordable(Amount payment, Amount monthly_income);

// Splits each payment in interest and principal; the last one pays off what remains. The lines have room for the months.
void mortgage_schedule(Amount principal, int months, Rate annual_rate, MortgageLine *lines);

#endif
