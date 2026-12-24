#ifndef APPLICATION_SAVINGS_CALCULATOR_H
#define APPLICATION_SAVINGS_CALCULATOR_H

#include "domain/amount.h"

// The interest and fees of the Savings product.

#define SAVINGS_BASE_RATE 15000 // 1.50 %
#define SAVINGS_RATE_CAP 30000 // 3.00 %
#define SAVINGS_MONTHLY_FEE WHOLE(4)
#define SAVINGS_MINIMUM_BALANCE WHOLE(1000)
#define SAVINGS_FREE_TRANSACTIONS 5
#define SAVINGS_PER_TRANSACTION_FEE 25
#define SAVINGS_FEE_CAP WHOLE(15)

// Follows the balance and how long the contract has run.
Rate savings_annual_rate(Amount balance, int tenure_months);

// The interest of one month, rounded to cents.
Amount savings_monthly_interest(Amount balance, int tenure_months);

// Charges low balances and extra transactions, up to the cap.
Amount savings_fee(Amount balance, int transactions);

// The balance after some months of interest and fees, without transactions.
Amount savings_project(Amount balance, int months, int tenure_months);

// Writes the interest of each month on an unchanged balance; the schedule has room for the months.
void savings_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule);

#endif
