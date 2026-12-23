use bank::application::rewards::calculator::*;
use rust_decimal::dec;

#[test]
fn annual_rate_follows_the_balance_tiers() {
    for (balance, tenure, expected) in [
        (dec!(999), 0, dec!(0.0050)),
        (dec!(1000), 12, dec!(0.0070)),
        (dec!(10_000), 30, dec!(0.0100)),
        (dec!(20_000), 36, dec!(0.0100)),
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
        (dec!(1500), 0, dec!(0.88)),
        (dec!(11_000), 30, dec!(9.17)),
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
        (dec!(249), 13, dec!(2.15)),
        (dec!(250), 10, dec!(0.00)),
        (dec!(260), 1010, dec!(6.00)),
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
    assert_eq!(dec!(1007.03), project(dec!(1000), 12, 0));
}

#[test]
fn interest_schedule_has_a_line_per_month() {
    let schedule = interest_schedule(dec!(10_000), 3, 23);
    assert_eq!(3, schedule.len());
    assert_eq!(dec!(7.08), schedule[0]);
    assert!(schedule[2] >= schedule[0]);
}
