#include "application/rewards/calculator.h"

Rate rewards_annual_rate(Amount balance, int tenure_months)
{
    Rate rate = REWARDS_BASE_RATE;
    if (balance >= WHOLE(10000)) {
        rate += 3500; // 0.35 %
    } else if (balance >= WHOLE(1000)) {
        rate += 2000; // 0.20 %
    }

    if (tenure_months > 24) {
        rate += 2500; // 0.25 %
    }

    return smallest_of(rate, REWARDS_RATE_CAP);
}

Amount rewards_monthly_interest(Amount balance, int tenure_months)
{
    if (balance <= 0) {
        return 0;
    }

    Rate rate = rewards_annual_rate(balance, tenure_months);
    return div_round(balance * rate, 12 * RATE_SCALE);
}

Amount rewards_fee(Amount balance, int transactions)
{
    Amount fee = 0;
    if (balance < REWARDS_MINIMUM_BALANCE) {
        fee = REWARDS_MONTHLY_FEE;
    }

    int64_t extra = largest_of(0, transactions - REWARDS_FREE_TRANSACTIONS);
    fee += extra * REWARDS_PER_TRANSACTION_FEE;
    return smallest_of(fee, REWARDS_FEE_CAP);
}

Amount rewards_project(Amount balance, int months, int tenure_months)
{
    Amount projected = balance;
    for (int month = 0; month < months; month++) {
        projected += rewards_monthly_interest(projected, tenure_months + month) - rewards_fee(projected, 0);
    }

    return projected;
}

void rewards_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule)
{
    for (int month = 0; month < months; month++) {
        schedule[month] = rewards_monthly_interest(balance, tenure_months + month);
    }
}
