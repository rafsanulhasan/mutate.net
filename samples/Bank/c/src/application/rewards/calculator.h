#ifndef APPLICATION_REWARDS_CALCULATOR_H
#define APPLICATION_REWARDS_CALCULATOR_H

#include "domain/amount.h"

// The interest and fees of the Rewards product.

#define REWARDS_BASE_RATE 5000 // 0.50 %
#define REWARDS_RATE_CAP 10000 // 1.00 %
#define REWARDS_MONTHLY_FEE WHOLE(2)
#define REWARDS_MINIMUM_BALANCE WHOLE(250)
#define REWARDS_FREE_TRANSACTIONS 10
#define REWARDS_PER_TRANSACTION_FEE 5
#define REWARDS_FEE_CAP WHOLE(6)

// Follows the balance and how long the contract has run.
Rate rewards_annual_rate(Amount balance, int tenure_months);

// The interest of one month, rounded to cents.
Amount rewards_monthly_interest(Amount balance, int tenure_months);

// Charges low balances and extra transactions, up to the cap.
Amount rewards_fee(Amount balance, int transactions);

// The balance after some months of interest and fees, without transactions.
Amount rewards_project(Amount balance, int months, int tenure_months);

// Writes the interest of each month on an unchanged balance; the schedule has room for the months.
void rewards_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule);

#endif
