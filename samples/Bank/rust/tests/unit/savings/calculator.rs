use bank::application::savings::calculator::*;
use rust_decimal::dec;

#[test]
fn annual_rate_follows_the_balance_tiers() {
    for (balance, tenure, expected) in [
        (dec!(4999), 0, dec!(0.0150)),
        (dec!(5000), 12, dec!(0.0190)),
        (dec!(50_000), 30, dec!(0.0265)),
        (dec!(100_000), 36, dec!(0.0265)),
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
        (dec!(5500), 0, dec!(8.71)),
        (dec!(51_000), 30, dec!(112.62)),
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
        (dec!(999), 8, dec!(4.75)),
        (dec!(1000), 5, dec!(0.00)),
        (dec!(1010), 1005, dec!(15.00)),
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
    assert_eq!(dec!(5095.83), project(dec!(5000), 12, 0));
}

#[test]
fn interest_schedule_has_a_line_per_month() {
    let schedule = interest_schedule(dec!(50_000), 3, 23);
    assert_eq!(3, schedule.len());
    assert_eq!(dec!(100.00), schedule[0]);
    assert!(schedule[2] >= schedule[0]);
}
