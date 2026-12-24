#include "application/payments/calculator.h"

int payments_score(const RiskSignals *signals)
{
    int64_t score = 0;
    if (signals->amount > PAYMENTS_HIGH_AMOUNT) {
        score += 30;
    } else if (signals->amount > PAYMENTS_MEDIUM_AMOUNT) {
        score += 15;
    }

    if (signals->country_mismatch) {
        score += 25;
    }

    if (signals->new_device) {
        score += 10;
    }

    score += smallest_of(signals->recent_attempts * 5, 20);
    if (signals->account_age_days < 30) {
        score += 15;
    }

    return (int)smallest_of(largest_of(score, 0), 100);
}

Decision payments_decide(int score)
{
    if (score >= PAYMENTS_BLOCK_AT) {
        return DECISION_BLOCK;
    }

    if (score >= PAYMENTS_REVIEW_AT) {
        return DECISION_REVIEW;
    }

    return DECISION_APPROVE;
}

Amount payments_fee(Amount amount, bool international)
{
    Amount fee = largest_of(PAYMENTS_MINIMUM_FEE, div_round(amount * PAYMENTS_FEE_RATE, RATE_SCALE));
    if (international) {
        fee += PAYMENTS_INTERNATIONAL_SURCHARGE;
    }

    return smallest_of(fee, PAYMENTS_MAXIMUM_FEE);
}

DecisionCounts payments_summarize(const RiskSignals *batch, size_t count)
{
    DecisionCounts counts = {0};
    for (size_t i = 0; i < count; i++) {
        counts.count[payments_decide(payments_score(&batch[i]))]++;
    }

    return counts;
}
