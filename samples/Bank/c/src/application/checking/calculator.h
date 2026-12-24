#ifndef APPLICATION_CHECKING_CALCULATOR_H
#define APPLICATION_CHECKING_CALCULATOR_H

#include "domain/amount.h"

// The interest and fees of the Checking product.

#define CHECKING_BASE_RATE 1000 // 0.10 %
#define CHECKING_RATE_CAP 5000 // 0.50 %
#define CHECKING_MONTHLY_FEE 750
#define CHECKING_MINIMUM_BALANCE WHOLE(500)
#define CHECKING_FREE_TRANSACTIONS 20
#define CHECKING_PER_TRANSACTION_FEE 10
#define CHECKING_FEE_CAP WHOLE(25)

// Follows the balance and how long the contract has run.
Rate checking_annual_rate(Amount balance, int tenure_months);

// The interest of one month, rounded to cents.
Amount checking_monthly_interest(Amount balance, int tenure_months);

// Charges low balances and extra transactions, up to the cap.
Amount checking_fee(Amount balance, int transactions);

// The balance after some months of interest and fees, without transactions.
Amount checking_project(Amount balance, int months, int tenure_months);

// Writes the interest of each month on an unchanged balance; the schedule has room for the months.
void checking_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule);

#endif
