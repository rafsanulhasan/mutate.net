#include "application/foreign_exchange/calculator.h"

int foreign_exchange_score(const RiskSignals *signals)
{
    int64_t score = 0;
    if (signals->amount > FOREIGN_EXCHANGE_HIGH_AMOUNT) {
        score += 30;
    } else if (signals->amount > FOREIGN_EXCHANGE_MEDIUM_AMOUNT) {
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

Decision foreign_exchange_decide(int score)
{
    if (score >= FOREIGN_EXCHANGE_BLOCK_AT) {
        return DECISION_BLOCK;
    }

    if (score >= FOREIGN_EXCHANGE_REVIEW_AT) {
        return DECISION_REVIEW;
    }

    return DECISION_APPROVE;
}

Amount foreign_exchange_fee(Amount amount, bool international)
{
    Amount fee = largest_of(FOREIGN_EXCHANGE_MINIMUM_FEE, div_round(amount * FOREIGN_EXCHANGE_FEE_RATE, RATE_SCALE));
    if (international) {
        fee += FOREIGN_EXCHANGE_INTERNATIONAL_SURCHARGE;
    }

    return smallest_of(fee, FOREIGN_EXCHANGE_MAXIMUM_FEE);
}

DecisionCounts foreign_exchange_summarize(const RiskSignals *batch, size_t count)
{
    DecisionCounts counts = {0};
    for (size_t i = 0; i < count; i++) {
        counts.count[foreign_exchange_decide(foreign_exchange_score(&batch[i]))]++;
    }

    return counts;
}
