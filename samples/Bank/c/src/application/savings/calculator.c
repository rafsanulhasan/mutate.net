#include "application/savings/calculator.h"

Rate savings_annual_rate(Amount balance, int tenure_months)
{
    Rate rate = SAVINGS_BASE_RATE;
    if (balance >= WHOLE(50000)) {
        rate += 9000; // 0.90 %
    } else if (balance >= WHOLE(5000)) {
        rate += 4000; // 0.40 %
    }

    if (tenure_months > 24) {
        rate += 2500; // 0.25 %
    }

    return smallest_of(rate, SAVINGS_RATE_CAP);
}

Amount savings_monthly_interest(Amount balance, int tenure_months)
{
    if (balance <= 0) {
        return 0;
    }

    Rate rate = savings_annual_rate(balance, tenure_months);
    return div_round(balance * rate, 12 * RATE_SCALE);
}

Amount savings_fee(Amount balance, int transactions)
{
    Amount fee = 0;
    if (balance < SAVINGS_MINIMUM_BALANCE) {
        fee = SAVINGS_MONTHLY_FEE;
    }

    int64_t extra = largest_of(0, transactions - SAVINGS_FREE_TRANSACTIONS);
    fee += extra * SAVINGS_PER_TRANSACTION_FEE;
    return smallest_of(fee, SAVINGS_FEE_CAP);
}

Amount savings_project(Amount balance, int months, int tenure_months)
{
    Amount projected = balance;
    for (int month = 0; month < months; month++) {
        projected += savings_monthly_interest(projected, tenure_months + month) - savings_fee(projected, 0);
    }

    return projected;
}

void savings_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule)
{
    for (int month = 0; month < months; month++) {
        schedule[month] = savings_monthly_interest(balance, tenure_months + month);
    }
}
