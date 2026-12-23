//! Risk scoring and charges of the foreign exchange product.

use std::collections::BTreeMap;

use rust_decimal::{Decimal, dec};

use crate::application::{Decision, RiskSignals};

pub const HIGH_AMOUNT: Decimal = dec!(20_000);
pub const MEDIUM_AMOUNT: Decimal = dec!(5000);
pub const REVIEW_AT: i32 = 45;
pub const BLOCK_AT: i32 = 80;
pub const FEE_RATE: Decimal = dec!(0.0040);
pub const MINIMUM_FEE: Decimal = dec!(1.00);
pub const MAXIMUM_FEE: Decimal = dec!(75.00);
pub const INTERNATIONAL_SURCHARGE: Decimal = dec!(5.00);

/// The risk from 0 to 100.
pub fn score(signals: &RiskSignals) -> i32 {
    let mut score = 0;
    if signals.amount > HIGH_AMOUNT {
        score += 30;
    } else if signals.amount > MEDIUM_AMOUNT {
        score += 15;
    }

    if signals.country_mismatch {
        score += 25;
    }

    if signals.new_device {
        score += 10;
    }

    score += (signals.recent_attempts * 5).min(20);
    if signals.account_age_days < 30 {
        score += 15;
    }

    score.clamp(0, 100)
}

pub fn decide(score: i32) -> Decision {
    if score >= BLOCK_AT {
        Decision::Block
    } else if score >= REVIEW_AT {
        Decision::Review
    } else {
        Decision::Approve
    }
}

pub fn fee(amount: Decimal, international: bool) -> Decimal {
    let mut fee = MINIMUM_FEE.max((amount * FEE_RATE).round_dp(2));
    if international {
        fee += INTERNATIONAL_SURCHARGE;
    }

    fee.min(MAXIMUM_FEE)
}

/// How many of the signals lead to each decision.
pub fn summarize(batch: &[RiskSignals]) -> BTreeMap<Decision, usize> {
    let mut counts = BTreeMap::new();
    for signals in batch {
        *counts.entry(decide(score(signals))).or_insert(0) += 1;
    }

    counts
}
