#include "application/compliance/calculator.h"

int compliance_score(const RiskSignals *signals)
{
    int64_t score = 0;
    if (signals->amount > COMPLIANCE_HIGH_AMOUNT) {
        score += 30;
    } else if (signals->amount > COMPLIANCE_MEDIUM_AMOUNT) {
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

Decision compliance_decide(int score)
{
    if (score >= COMPLIANCE_BLOCK_AT) {
        return DECISION_BLOCK;
    }

    if (score >= COMPLIANCE_REVIEW_AT) {
        return DECISION_REVIEW;
    }

    return DECISION_APPROVE;
}

Amount compliance_fee(Amount amount, bool international)
{
    Amount fee = largest_of(COMPLIANCE_MINIMUM_FEE, div_round(amount * COMPLIANCE_FEE_RATE, RATE_SCALE));
    if (international) {
        fee += COMPLIANCE_INTERNATIONAL_SURCHARGE;
    }

    return smallest_of(fee, COMPLIANCE_MAXIMUM_FEE);
}

DecisionCounts compliance_summarize(const RiskSignals *batch, size_t count)
{
    DecisionCounts counts = {0};
    for (size_t i = 0; i < count; i++) {
        counts.count[compliance_decide(compliance_score(&batch[i]))]++;
    }

    return counts;
}
