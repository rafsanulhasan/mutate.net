use bank::domain::products::{
    car_loan, checking, compliance, credit_card, foreign_exchange, fraud, mortgage, payments,
    personal_loan, rewards, savings, term_deposit,
};
use bank::domain::{Customer, ProductTier, RiskRating, Segment};
use chrono::NaiveDate;
use rust_decimal::dec;
use uuid::Uuid;

use crate::date;

const TODAY: NaiveDate = NaiveDate::from_ymd_opt(2026, 6, 15).unwrap();

fn person(birth_year: i32, country: &str, risk: RiskRating, segment: Segment) -> Customer {
    Customer {
        id: Uuid::new_v4(),
        name: "P".to_string(),
        date_of_birth: date(birth_year, 1, 1),
        country: country.to_string(),
        risk,
        segment,
        monthly_income: dec!(3000),
    }
}

#[test]
fn savings_eligibility() {
    assert!(savings::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!savings::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!savings::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!savings::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn savings_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(10_000), ProductTier::Gold),
        (Segment::Business, dec!(10_000), ProductTier::Silver),
        (Segment::Retail, dec!(2500), ProductTier::Silver),
        (Segment::Retail, dec!(2499), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            savings::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn checking_eligibility() {
    assert!(checking::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!checking::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!checking::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!checking::is_eligible(
        &person(2011, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn checking_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(20_000), ProductTier::Gold),
        (Segment::Business, dec!(20_000), ProductTier::Silver),
        (Segment::Retail, dec!(5000), ProductTier::Silver),
        (Segment::Retail, dec!(4999), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            checking::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn term_deposit_eligibility() {
    assert!(term_deposit::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!term_deposit::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!term_deposit::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!term_deposit::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn term_deposit_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(30_000), ProductTier::Gold),
        (Segment::Business, dec!(30_000), ProductTier::Silver),
        (Segment::Retail, dec!(7500), ProductTier::Silver),
        (Segment::Retail, dec!(7499), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            term_deposit::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn rewards_eligibility() {
    assert!(rewards::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!rewards::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!rewards::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!rewards::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn rewards_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(40_000), ProductTier::Gold),
        (Segment::Business, dec!(40_000), ProductTier::Silver),
        (Segment::Retail, dec!(10_000), ProductTier::Silver),
        (Segment::Retail, dec!(9999), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            rewards::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn mortgage_eligibility() {
    assert!(mortgage::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!mortgage::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!mortgage::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!mortgage::is_eligible(
        &person(2006, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn mortgage_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(10_000), ProductTier::Gold),
        (Segment::Business, dec!(10_000), ProductTier::Silver),
        (Segment::Retail, dec!(2500), ProductTier::Silver),
        (Segment::Retail, dec!(2499), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            mortgage::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn personal_loan_eligibility() {
    assert!(personal_loan::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!personal_loan::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!personal_loan::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!personal_loan::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn personal_loan_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(20_000), ProductTier::Gold),
        (Segment::Business, dec!(20_000), ProductTier::Silver),
        (Segment::Retail, dec!(5000), ProductTier::Silver),
        (Segment::Retail, dec!(4999), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            personal_loan::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn car_loan_eligibility() {
    assert!(car_loan::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!car_loan::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!car_loan::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!car_loan::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn car_loan_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(30_000), ProductTier::Gold),
        (Segment::Business, dec!(30_000), ProductTier::Silver),
        (Segment::Retail, dec!(7500), ProductTier::Silver),
        (Segment::Retail, dec!(7499), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            car_loan::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn credit_card_eligibility() {
    assert!(credit_card::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!credit_card::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!credit_card::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!credit_card::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn credit_card_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(40_000), ProductTier::Gold),
        (Segment::Business, dec!(40_000), ProductTier::Silver),
        (Segment::Retail, dec!(10_000), ProductTier::Silver),
        (Segment::Retail, dec!(9999), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            credit_card::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn payments_eligibility() {
    assert!(payments::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!payments::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!payments::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!payments::is_eligible(
        &person(2011, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn payments_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(10_000), ProductTier::Gold),
        (Segment::Business, dec!(10_000), ProductTier::Silver),
        (Segment::Retail, dec!(2500), ProductTier::Silver),
        (Segment::Retail, dec!(2499), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            payments::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn fraud_eligibility() {
    assert!(fraud::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!fraud::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!fraud::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
}

#[test]
fn fraud_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(20_000), ProductTier::Gold),
        (Segment::Business, dec!(20_000), ProductTier::Silver),
        (Segment::Retail, dec!(5000), ProductTier::Silver),
        (Segment::Retail, dec!(4999), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            fraud::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn foreign_exchange_eligibility() {
    assert!(foreign_exchange::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!foreign_exchange::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!foreign_exchange::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
    assert!(!foreign_exchange::is_eligible(
        &person(2009, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
}

#[test]
fn foreign_exchange_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(30_000), ProductTier::Gold),
        (Segment::Business, dec!(30_000), ProductTier::Silver),
        (Segment::Retail, dec!(7500), ProductTier::Silver),
        (Segment::Retail, dec!(7499), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            foreign_exchange::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}

#[test]
fn compliance_eligibility() {
    assert!(compliance::is_eligible(
        &person(1980, "NL", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!compliance::is_eligible(
        &person(1980, "PT", RiskRating::Low, Segment::Retail),
        TODAY
    ));
    assert!(!compliance::is_eligible(
        &person(1980, "NL", RiskRating::Prohibited, Segment::Retail),
        TODAY
    ));
}

#[test]
fn compliance_tiers() {
    for (segment, amount, expected) in [
        (Segment::Premier, dec!(40_000), ProductTier::Gold),
        (Segment::Business, dec!(40_000), ProductTier::Silver),
        (Segment::Retail, dec!(10_000), ProductTier::Silver),
        (Segment::Retail, dec!(9999), ProductTier::Bronze),
    ] {
        let customer = person(1980, "NL", RiskRating::Low, segment);
        assert_eq!(
            expected,
            compliance::tier_for(&customer, amount),
            "{segment:?} with {amount}"
        );
    }
}
