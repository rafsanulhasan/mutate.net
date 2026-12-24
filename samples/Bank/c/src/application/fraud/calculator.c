#include "application/fraud/calculator.h"

int fraud_score(const RiskSignals *signals)
{
    int64_t score = 0;
    if (signals->amount > FRAUD_HIGH_AMOUNT) {
        score += 30;
    } else if (signals->amount > FRAUD_MEDIUM_AMOUNT) {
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

Decision fraud_decide(int score)
{
    if (score >= FRAUD_BLOCK_AT) {
        return DECISION_BLOCK;
    }

    if (score >= FRAUD_REVIEW_AT) {
        return DECISION_REVIEW;
    }

    return DECISION_APPROVE;
}

Amount fraud_fee(Amount amount, bool international)
{
    Amount fee = largest_of(FRAUD_MINIMUM_FEE, div_round(amount * FRAUD_FEE_RATE, RATE_SCALE));
    if (international) {
        fee += FRAUD_INTERNATIONAL_SURCHARGE;
    }

    return smallest_of(fee, FRAUD_MAXIMUM_FEE);
}

DecisionCounts fraud_summarize(const RiskSignals *batch, size_t count)
{
    DecisionCounts counts = {0};
    for (size_t i = 0; i < count; i++) {
        counts.count[fraud_decide(fraud_score(&batch[i]))]++;
    }

    return counts;
}
