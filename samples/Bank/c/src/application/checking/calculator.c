#include "application/checking/calculator.h"

Rate checking_annual_rate(Amount balance, int tenure_months)
{
    Rate rate = CHECKING_BASE_RATE;
    if (balance >= WHOLE(25000)) {
        rate += 1500; // 0.15 %
    } else if (balance >= WHOLE(2500)) {
        rate += 500; // 0.05 %
    }

    if (tenure_months > 24) {
        rate += 2500; // 0.25 %
    }

    return smallest_of(rate, CHECKING_RATE_CAP);
}

Amount checking_monthly_interest(Amount balance, int tenure_months)
{
    if (balance <= 0) {
        return 0;
    }

    Rate rate = checking_annual_rate(balance, tenure_months);
    return div_round(balance * rate, 12 * RATE_SCALE);
}

Amount checking_fee(Amount balance, int transactions)
{
    Amount fee = 0;
    if (balance < CHECKING_MINIMUM_BALANCE) {
        fee = CHECKING_MONTHLY_FEE;
    }

    int64_t extra = largest_of(0, transactions - CHECKING_FREE_TRANSACTIONS);
    fee += extra * CHECKING_PER_TRANSACTION_FEE;
    return smallest_of(fee, CHECKING_FEE_CAP);
}

Amount checking_project(Amount balance, int months, int tenure_months)
{
    Amount projected = balance;
    for (int month = 0; month < months; month++) {
        projected += checking_monthly_interest(projected, tenure_months + month) - checking_fee(projected, 0);
    }

    return projected;
}

void checking_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule)
{
    for (int month = 0; month < months; month++) {
        schedule[month] = checking_monthly_interest(balance, tenure_months + month);
    }
}
