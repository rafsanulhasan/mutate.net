use bank::application::payments::calculator::*;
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
        (dec!(2501), true, false, 1, 400, 45),
        (dec!(10_001), true, true, 2, 10, 90),
        (dec!(10_001), true, true, 9, 1, 100),
        (dec!(2500), false, true, 0, 30, 10),
    ] {
        let signals = signals(amount, mismatch, new_device, attempts, age_days);
        assert_eq!(expected, score(&signals), "{signals:?}");
    }
}

#[test]
fn decision_follows_the_thresholds() {
    for (score, expected) in [
        (70, Decision::Block),
        (40, Decision::Review),
        (39, Decision::Approve),
    ] {
        assert_eq!(expected, decide(score), "{score}");
    }
}

#[test]
fn fee_has_a_floor_a_cap_and_a_surcharge() {
    for (amount, international, expected) in [
        (dec!(100), false, dec!(0.50)),
        (dec!(100_000), true, dec!(25.00)),
        (dec!(5000), false, dec!(7.50)),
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
        signals(dec!(10_000) + dec!(1), true, true, 9, 1),
    ]);
    assert_eq!(2, summary[&Decision::Approve]);
    assert_eq!(1, summary[&Decision::Block]);
    assert!(!summary.contains_key(&Decision::Review));
}
