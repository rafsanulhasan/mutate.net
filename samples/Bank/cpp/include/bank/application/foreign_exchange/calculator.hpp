#pragma once

#include <map>
#include <vector>

#include "bank/application/risk.hpp"

namespace bank::application::foreign_exchange {

// The thresholds and charges of the product.
inline constexpr domain::Amount high_amount{20'000'00};
inline constexpr domain::Amount medium_amount{5'000'00};
inline constexpr int review_at = 45;
inline constexpr int block_at = 80;
inline constexpr domain::Rate fee_rate{4'000};  // 0.40 %
inline constexpr domain::Amount minimum_fee{1'00};
inline constexpr domain::Amount maximum_fee{75'00};
inline constexpr domain::Amount international_surcharge{5'00};

/// Works out the risk score and charges of the Foreign Exchange product.
struct Calculator {
    /// Weighs the signals, from 0 to 100.
    static int score(const RiskSignals& signals);

    /// Compares a score with the thresholds.
    static Decision decide(int score);

    /// Has a floor, a surcharge across borders and a cap.
    static domain::Amount fee(domain::Amount amount, bool international);

    /// Counts the decisions over a batch.
    static std::map<Decision, int> summarize(const std::vector<RiskSignals>& batch);
};

}  // namespace bank::application::foreign_exchange
