#include "application/credit_card/calculator.h"

#include <math.h>

Rate credit_card_apr(RiskRating risk, int months)
{
    Rate apr = CREDIT_CARD_BASE_APR;
    switch (risk) {
    case RISK_LOW:
        break;
    case RISK_MEDIUM:
        apr += 15000; // 1.50 %
        break;
    case RISK_HIGH:
        apr += 40000; // 4.00 %
        break;
    default:
        apr += 80000; // 8.00 %
        break;
    }

    if (months > CREDIT_CARD_LONG_TERM_MONTHS) {
        apr += 5000; // 0.50 %
    }

    return smallest_of(largest_of(apr, CREDIT_CARD_MIN_APR), CREDIT_CARD_MAX_APR);
}

Amount credit_card_monthly_payment(Amount principal, int months, Rate annual_rate)
{
    if (principal <= 0 || months <= 0) {
        return 0;
    }

    if (annual_rate == 0) {
        return div_round(principal, months);
    }

    // The annuity factor is no exact number of anything, so it is the one figure in floating point.
    double r = (double)annual_rate / RATE_SCALE / 12;
    double factor = 1;
    for (int i = 0; i < months; i++) {
        factor *= 1 + r;
    }

    // Rounds half to even.
    return (Amount)rint((double)principal * r * factor / (factor - 1));
}

Amount credit_card_total_interest(Amount principal, int months, Rate annual_rate)
{
    return credit_card_monthly_payment(principal, months, annual_rate) * months - principal;
}

// Multiplies out payment / income <= CREDIT_CARD_MAX_DEBT_RATIO, to be exact.
bool credit_card_is_affordable(Amount payment, Amount monthly_income)
{
    return monthly_income > 0 && payment * RATE_SCALE <= monthly_income * CREDIT_CARD_MAX_DEBT_RATIO;
}

void credit_card_schedule(Amount principal, int months, Rate annual_rate, CreditCardLine *lines)
{
    Amount payment = credit_card_monthly_payment(principal, months, annual_rate);
    Amount remaining = principal;
    for (int month = 1; month <= months; month++) {
        Amount interest = div_round(remaining * annual_rate, 12 * RATE_SCALE);
        Amount part = payment - interest;
        if (month == months) {
            part = remaining;
        }

        remaining -= part;
        lines[month - 1] = (CreditCardLine){month, part + interest, interest, part, remaining};
    }
}
