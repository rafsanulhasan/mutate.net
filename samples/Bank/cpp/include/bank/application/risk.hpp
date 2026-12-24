#pragma once

#include "bank/domain/amount.hpp"

namespace bank::application {

/// The signals a scoring product weighs.
struct RiskSignals {
    domain::Amount amount;
    bool country_mismatch = false;
    bool new_device = false;
    int recent_attempts = 0;
    int account_age_days = 0;
};

/// The outcome of scoring.
enum class Decision { approve, review, block };

}  // namespace bank::application
