#ifndef APPLICATION_PERSONAL_LOAN_CALCULATOR_H
#define APPLICATION_PERSONAL_LOAN_CALCULATOR_H

#include "domain/amount.h"
#include "domain/customer.h"

// The pricing and affordability of the Personal Loan product.

#define PERSONAL_LOAN_BASE_APR 69000 // 6.90 %
#define PERSONAL_LOAN_MIN_APR 45000 // 4.50 %
#define PERSONAL_LOAN_MAX_APR 160000 // 16.00 %
#define PERSONAL_LOAN_LONG_TERM_MONTHS 60
#define PERSONAL_LOAN_MAX_DEBT_RATIO 250000 // 25.00 %

// One month of a repayment schedule.
typedef struct {
    int month;
    Amount payment;
    Amount interest;
    Amount principal;
    Amount remaining;
} PersonalLoanLine;

// Adds margins for the risk and a long term, within bounds.
Rate personal_loan_apr(RiskRating risk, int months);

// The level payment that pays off the principal, rounded to cents.
Amount personal_loan_monthly_payment(Amount principal, int months, Rate annual_rate);

// What the loan costs over its term.
Amount personal_loan_total_interest(Amount principal, int months, Rate annual_rate);

// Compares the payment with the income.
bool personal_loan_is_affordable(Amount payment, Amount monthly_income);

// Splits each payment in interest and principal; the last one pays off what remains. The lines have room for the months.
void personal_loan_schedule(Amount principal, int months, Rate annual_rate, PersonalLoanLine *lines);

#endif
