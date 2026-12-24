#include "bank/application/foreign_exchange/calculator.hpp"

#include <algorithm>

namespace bank::application::foreign_exchange {

using domain::Amount;

int Calculator::score(const RiskSignals& signals) {
    int score = 0;
    if (signals.amount > high_amount) {
        score += 30;
    } else if (signals.amount > medium_amount) {
        score += 15;
    }

    if (signals.country_mismatch) {
        score += 25;
    }

    if (signals.new_device) {
        score += 10;
    }

    score += std::min(signals.recent_attempts * 5, 20);
    if (signals.account_age_days < 30) {
        score += 15;
    }

    return std::min(std::max(score, 0), 100);
}

Decision Calculator::decide(int score) {
    if (score >= block_at) {
        return Decision::block;
    }

    return score >= review_at ? Decision::review : Decision::approve;
}

Amount Calculator::fee(Amount amount, bool international) {
    Amount fee = std::max(minimum_fee, Amount{domain::div_round(amount.units * fee_rate.units, domain::rate_scale)});
    if (international) {
        fee += international_surcharge;
    }

    return std::min(fee, maximum_fee);
}

std::map<Decision, int> Calculator::summarize(const std::vector<RiskSignals>& batch) {
    std::map<Decision, int> counts;
    for (const RiskSignals& signals : batch) {
        counts[decide(score(signals))]++;
    }

    return counts;
}

}  // namespace bank::application::foreign_exchange
