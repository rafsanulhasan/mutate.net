#ifndef APPLICATION_CREDIT_CARD_CALCULATOR_H
#define APPLICATION_CREDIT_CARD_CALCULATOR_H

#include "domain/amount.h"
#include "domain/customer.h"

// The pricing and affordability of the Credit Card product.

#define CREDIT_CARD_BASE_APR 149000 // 14.90 %
#define CREDIT_CARD_MIN_APR 99000 // 9.90 %
#define CREDIT_CARD_MAX_APR 249000 // 24.90 %
#define CREDIT_CARD_LONG_TERM_MONTHS 24
#define CREDIT_CARD_MAX_DEBT_RATIO 100000 // 10.00 %

// One month of a repayment schedule.
typedef struct {
    int month;
    Amount payment;
    Amount interest;
    Amount principal;
    Amount remaining;
} CreditCardLine;

// Adds margins for the risk and a long term, within bounds.
Rate credit_card_apr(RiskRating risk, int months);

// The level payment that pays off the principal, rounded to cents.
Amount credit_card_monthly_payment(Amount principal, int months, Rate annual_rate);

// What the loan costs over its term.
Amount credit_card_total_interest(Amount principal, int months, Rate annual_rate);

// Compares the payment with the income.
bool credit_card_is_affordable(Amount payment, Amount monthly_income);

// Splits each payment in interest and principal; the last one pays off what remains. The lines have room for the months.
void credit_card_schedule(Amount principal, int months, Rate annual_rate, CreditCardLine *lines);

#endif
