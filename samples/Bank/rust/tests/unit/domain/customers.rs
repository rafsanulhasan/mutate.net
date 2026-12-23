use bank::domain::{Customer, Error, Errors, Result, RiskRating, Segment, iban};
use chrono::NaiveDate;
use rust_decimal::Decimal;
use uuid::Uuid;

use super::date;

fn customer(name: &str, date_of_birth: NaiveDate, segment: Segment) -> Customer {
    Customer {
        id: Uuid::new_v4(),
        name: name.to_string(),
        date_of_birth,
        country: "NL".to_string(),
        risk: RiskRating::Low,
        segment,
        monthly_income: Decimal::ZERO,
    }
}

#[test]
fn age_counts_full_years() {
    let today = date(2026, 6, 15);
    for (year, month, day, age) in [
        (2000, 6, 15, 26),
        (2000, 6, 16, 25),
        (2008, 6, 15, 18),
        (2008, 6, 16, 17),
    ] {
        let customer = customer("A", date(year, month, day), Segment::Retail);
        assert_eq!(age, customer.age_on(today));
        assert_eq!(age >= 18, customer.is_adult_on(today));
    }
}

#[test]
fn business_customers_are_labelled() {
    let customer = customer("Acme", date(2000, 1, 1), Segment::Business);
    assert_eq!("Acme (business)", customer.display_name());
}

#[test]
fn iban_round_trip() {
    for (country, bank, number) in [("NL", "ABNA", 417_164_300), ("DE", "DEUT", 123_456_789)] {
        let iban = iban::build(country, bank, number);
        assert!(iban.starts_with(country), "{iban}");
        assert!(iban::is_valid(&iban), "{iban}");
        let (start, last) = iban.split_at(iban.len() - 1);
        let other = if last == "0" { "1" } else { "0" };
        assert!(!iban::is_valid(&format!("{start}{other}")), "{iban}");
    }
}

#[test]
fn invalid_ibans() {
    for iban in ["", "NL12", "NL91 ABNA 0417 1643 0!"] {
        assert!(!iban::is_valid(iban), "{iban:?}");
    }
}

#[test]
fn results_carry_errors() {
    let ok: Result<i32> = Ok(2);
    assert_eq!(Ok(4), ok.map(|value| value * 2));
    let failed: Result<i32> = Err(Errors::from(Error::not_found("thing")));
    let errors = failed.map(|value| value * 2).unwrap_err();
    assert!(errors.has("thing.notFound"));
}
