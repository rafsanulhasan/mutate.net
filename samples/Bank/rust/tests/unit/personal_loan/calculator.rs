use bank::application::personal_loan::calculator::*;
use bank::domain::RiskRating;
use rust_decimal::{Decimal, dec};

use crate::assert_in_range;

#[test]
fn apr_adds_risk_and_long_term_margins_within_bounds() {
    for (risk, months, expected) in [
        (RiskRating::Low, 12, dec!(0.0690)),
        (RiskRating::Medium, 61, dec!(0.0890)),
        (RiskRating::High, 60, dec!(0.1090)),
        (RiskRating::Prohibited, 72, dec!(0.1540)),
    ] {
        assert_eq!(expected, apr(risk, months), "{risk:?} over {months} months");
    }
}

#[test]
fn monthly_payment_amortizes_the_principal() {
    for (principal, months, rate, expected) in [
        (dec!(10_000), 12, dec!(0.05), dec!(856.07)),
        (dec!(250_000), 240, dec!(0.04), dec!(1514.95)),
        (dec!(5000), 36, dec!(0.12), dec!(166.07)),
    ] {
        let payment = monthly_payment(principal, months, rate);
        assert_in_range(payment, expected - dec!(0.02), expected + dec!(0.02));
    }
}

#[test]
fn zero_rate_splits_the_principal_evenly() {
    assert_eq!(dec!(100), monthly_payment(dec!(1200), 12, Decimal::ZERO));
}

#[test]
fn nothing_to_pay_without_principal_or_term() {
    assert_eq!(
        Decimal::ZERO,
        monthly_payment(Decimal::ZERO, 12, dec!(0.05))
    );
    assert_eq!(Decimal::ZERO, monthly_payment(dec!(1000), 0, dec!(0.05)));
}

#[test]
fn affordability_compares_the_payment_with_income() {
    for (payment, income, expected) in [
        (dec!(100), dec!(4000), true),
        (dec!(1000.01), dec!(4000), false),
    ] {
        assert_eq!(
            expected,
            is_affordable(payment, income),
            "{payment} of {income}"
        );
    }
}

#[test]
fn schedule_pays_off_the_loan() {
    let lines = schedule(dec!(6000), 24, dec!(0.06));
    assert_eq!(24, lines.len());
    assert_eq!(Decimal::ZERO, lines[23].remaining);
    assert_eq!(dec!(30), lines[0].interest);
    let principal: Decimal = lines.iter().map(|line| line.principal).sum();
    assert_eq!(dec!(6000), principal);
}
