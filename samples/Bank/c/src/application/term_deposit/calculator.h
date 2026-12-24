#ifndef APPLICATION_TERM_DEPOSIT_CALCULATOR_H
#define APPLICATION_TERM_DEPOSIT_CALCULATOR_H

#include "domain/amount.h"

// The interest and fees of the Term Deposit product.

#define TERM_DEPOSIT_BASE_RATE 25000 // 2.50 %
#define TERM_DEPOSIT_RATE_CAP 40000 // 4.00 %
#define TERM_DEPOSIT_MONTHLY_FEE 0
#define TERM_DEPOSIT_MINIMUM_BALANCE 0
#define TERM_DEPOSIT_FREE_TRANSACTIONS 0
#define TERM_DEPOSIT_PER_TRANSACTION_FEE WHOLE(5)
#define TERM_DEPOSIT_FEE_CAP WHOLE(50)

// Follows the balance and how long the contract has run.
Rate term_deposit_annual_rate(Amount balance, int tenure_months);

// The interest of one month, rounded to cents.
Amount term_deposit_monthly_interest(Amount balance, int tenure_months);

// Charges low balances and extra transactions, up to the cap.
Amount term_deposit_fee(Amount balance, int transactions);

// The balance after some months of interest and fees, without transactions.
Amount term_deposit_project(Amount balance, int months, int tenure_months);

// Writes the interest of each month on an unchanged balance; the schedule has room for the months.
void term_deposit_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule);

#endif
