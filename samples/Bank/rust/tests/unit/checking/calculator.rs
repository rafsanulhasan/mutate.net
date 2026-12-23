use bank::application::checking::calculator::*;
use rust_decimal::dec;

#[test]
fn annual_rate_follows_the_balance_tiers() {
    for (balance, tenure, expected) in [
        (dec!(2499), 0, dec!(0.0010)),
        (dec!(2500), 12, dec!(0.0015)),
        (dec!(25_000), 30, dec!(0.0050)),
        (dec!(50_000), 36, dec!(0.0050)),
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
        (dec!(3000), 0, dec!(0.38)),
        (dec!(26_000), 30, dec!(10.83)),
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
        (dec!(499), 23, dec!(7.80)),
        (dec!(500), 20, dec!(0.00)),
        (dec!(510), 1020, dec!(25.00)),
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
    assert_eq!(dec!(2503.72), project(dec!(2500), 12, 0));
}

#[test]
fn interest_schedule_has_a_line_per_month() {
    let schedule = interest_schedule(dec!(25_000), 3, 23);
    assert_eq!(3, schedule.len());
    assert_eq!(dec!(5.21), schedule[0]);
    assert!(schedule[2] >= schedule[0]);
}
