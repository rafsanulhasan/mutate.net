#include "application/term_deposit/calculator.h"

Rate term_deposit_annual_rate(Amount balance, int tenure_months)
{
    Rate rate = TERM_DEPOSIT_BASE_RATE;
    if (balance >= WHOLE(100000)) {
        rate += 5000; // 0.50 %
    } else if (balance >= WHOLE(10000)) {
        rate += 2500; // 0.25 %
    }

    if (tenure_months > 24) {
        rate += 2500; // 0.25 %
    }

    return smallest_of(rate, TERM_DEPOSIT_RATE_CAP);
}

Amount term_deposit_monthly_interest(Amount balance, int tenure_months)
{
    if (balance <= 0) {
        return 0;
    }

    Rate rate = term_deposit_annual_rate(balance, tenure_months);
    return div_round(balance * rate, 12 * RATE_SCALE);
}

Amount term_deposit_fee(Amount balance, int transactions)
{
    Amount fee = 0;
    if (balance < TERM_DEPOSIT_MINIMUM_BALANCE) {
        fee = TERM_DEPOSIT_MONTHLY_FEE;
    }

    int64_t extra = largest_of(0, transactions - TERM_DEPOSIT_FREE_TRANSACTIONS);
    fee += extra * TERM_DEPOSIT_PER_TRANSACTION_FEE;
    return smallest_of(fee, TERM_DEPOSIT_FEE_CAP);
}

Amount term_deposit_project(Amount balance, int months, int tenure_months)
{
    Amount projected = balance;
    for (int month = 0; month < months; month++) {
        projected += term_deposit_monthly_interest(projected, tenure_months + month) - term_deposit_fee(projected, 0);
    }

    return projected;
}

void term_deposit_interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule)
{
    for (int month = 0; month < months; month++) {
        schedule[month] = term_deposit_monthly_interest(balance, tenure_months + month);
    }
}
