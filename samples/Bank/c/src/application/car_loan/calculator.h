#ifndef APPLICATION_CAR_LOAN_CALCULATOR_H
#define APPLICATION_CAR_LOAN_CALCULATOR_H

#include "domain/amount.h"
#include "domain/customer.h"

// The pricing and affordability of the Car Loan product.

#define CAR_LOAN_BASE_APR 55000 // 5.50 %
#define CAR_LOAN_MIN_APR 35000 // 3.50 %
#define CAR_LOAN_MAX_APR 120000 // 12.00 %
#define CAR_LOAN_LONG_TERM_MONTHS 48
#define CAR_LOAN_MAX_DEBT_RATIO 200000 // 20.00 %

// One month of a repayment schedule.
typedef struct {
    int month;
    Amount payment;
    Amount interest;
    Amount principal;
    Amount remaining;
} CarLoanLine;

// Adds margins for the risk and a long term, within bounds.
Rate car_loan_apr(RiskRating risk, int months);

// The level payment that pays off the principal, rounded to cents.
Amount car_loan_monthly_payment(Amount principal, int months, Rate annual_rate);

// What the loan costs over its term.
Amount car_loan_total_interest(Amount principal, int months, Rate annual_rate);

// Compares the payment with the income.
bool car_loan_is_affordable(Amount payment, Amount monthly_income);

// Splits each payment in interest and principal; the last one pays off what remains. The lines have room for the months.
void car_loan_schedule(Amount principal, int months, Rate annual_rate, CarLoanLine *lines);

#endif
