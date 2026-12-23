use bank::application::term_deposit::calculator::*;
use rust_decimal::dec;

#[test]
fn annual_rate_follows_the_balance_tiers() {
    for (balance, tenure, expected) in [
        (dec!(9999), 0, dec!(0.0250)),
        (dec!(10_000), 12, dec!(0.0275)),
        (dec!(100_000), 30, dec!(0.0325)),
        (dec!(200_000), 36, dec!(0.0325)),
    ] {
        assert_eq!(
            expected,
            annual_rate(balance, tenure),
            "{balance} after {tenure} months"
        );
    }
}

#[test]
fn monthly_interest_is_rounded_to_cents() {
    for (balance, tenure, expected) in [
        (dec!(0), 0, dec!(0)),
        (dec!(10_500), 0, dec!(24.06)),
        (dec!(101_000), 30, dec!(273.54)),
    ] {
        assert_eq!(
            expected,
            monthly_interest(balance, tenure),
            "{balance} after {tenure} months"
        );
    }
}

#[test]
fn fee_charges_low_balances_and_extra_transactions_up_to_the_cap() {
    for (balance, transactions, expected) in [
        (dec!(-1), 3, dec!(15.00)),
        (dec!(0), 0, dec!(0.00)),
        (dec!(10), 1000, dec!(50.00)),
    ] {
        assert_eq!(
            expected,
            fee(balance, transactions),
            "{balance} with {transactions} transactions"
        );
    }
}

#[test]
fn projection_compounds_interest_less_fees() {
    assert_eq!(dec!(10_278.49), project(dec!(10_000), 12, 0));
}

#[test]
fn interest_schedule_has_a_line_per_month() {
    let schedule = interest_schedule(dec!(100_000), 3, 23);
    assert_eq!(3, schedule.len());
    assert_eq!(dec!(250.00), schedule[0]);
    assert!(schedule[2] >= schedule[0]);
}
