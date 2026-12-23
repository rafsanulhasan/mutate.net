use bank::application::foreign_exchange::calculator::*;
use bank::application::{Decision, RiskSignals};
use rust_decimal::{Decimal, dec};

fn signals(
    amount: Decimal,
    country_mismatch: bool,
    new_device: bool,
    recent_attempts: i32,
    account_age_days: i64,
) -> RiskSignals {
    RiskSignals {
        amount,
        country_mismatch,
        new_device,
        recent_attempts,
        account_age_days,
    }
}

#[test]
fn score_weighs_the_signals() {
    for (amount, mismatch, new_device, attempts, age_days, expected) in [
        (dec!(100), false, false, 0, 400, 0),
        (dec!(5001), true, false, 1, 400, 45),
        (dec!(20_001), true, true, 2, 10, 90),
        (dec!(20_001), true, true, 9, 1, 100),
        (dec!(5000), false, true, 0, 30, 10),
    ] {
        let signals = signals(amount, mismatch, new_device, attempts, age_days);
        assert_eq!(expected, score(&signals), "{signals:?}");
    }
}

#[test]
fn decision_follows_the_thresholds() {
    for (score, expected) in [
        (80, Decision::Block),
        (45, Decision::Review),
        (44, Decision::Approve),
    ] {
        assert_eq!(expected, decide(score), "{score}");
    }
}

#[test]
fn fee_has_a_floor_a_cap_and_a_surcharge() {
    for (amount, international, expected) in [
        (dec!(100), false, dec!(1.00)),
        (dec!(100_000), true, dec!(75.00)),
        (dec!(5000), false, dec!(20.00)),
    ] {
        assert_eq!(
            expected,
            fee(amount, international),
            "{amount}, international: {international}"
        );
    }
}

#[test]
fn summary_counts_decisions() {
    let summary = summarize(&[
        signals(dec!(1), false, false, 0, 400),
        signals(dec!(1), false, false, 0, 400),
        signals(dec!(20_000) + dec!(1), true, true, 9, 1),
    ]);
    assert_eq!(2, summary[&Decision::Approve]);
    assert_eq!(1, summary[&Decision::Block]);
    assert!(!summary.contains_key(&Decision::Review));
}
