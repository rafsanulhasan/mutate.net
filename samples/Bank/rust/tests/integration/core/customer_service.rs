use bank::application::customers::{RegisterCustomer, initial_risk};
use bank::domain::{RiskRating, Segment};
use chrono::NaiveDate;
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use crate::fixture::{BankFixture, CustomerSpec};

fn registration(name: &str, birth_year: i32, country: &str) -> RegisterCustomer {
    RegisterCustomer {
        name: name.to_string(),
        date_of_birth: NaiveDate::from_ymd_opt(birth_year, 1, 1).unwrap(),
        country: country.to_string(),
        segment: Segment::Retail,
        monthly_income: dec!(1000),
    }
}

#[test]
fn initial_risk_adds_up_points() {
    for (country, segment, monthly_income, expected) in [
        ("NL", Segment::Retail, dec!(4000), RiskRating::Low),
        ("NL", Segment::Business, dec!(4000), RiskRating::Medium),
        ("PT", Segment::Retail, dec!(4000), RiskRating::Medium),
        ("PT", Segment::Business, dec!(0), RiskRating::High),
        ("DE", Segment::Retail, dec!(60_000), RiskRating::Medium),
        ("LU", Segment::Premier, dec!(0), RiskRating::Medium),
    ] {
        let request = RegisterCustomer {
            segment,
            monthly_income,
            ..registration("A", 1980, country)
        };
        assert_eq!(expected, initial_risk(&request), "{request:?}");
    }
}

#[test]
fn invalid_registrations_are_refused() {
    let fixture = BankFixture::new();
    for (name, country, code) in [
        ("", "NL", "name.required"),
        ("Ann", "nl", "country.format"),
        ("Ann", "XX", "country.sanctioned"),
    ] {
        let service = &fixture.bank.customer_service;
        let result = service.register(&registration(name, 1990, country));
        assert!(result.unwrap_err().has(code), "{code}");
    }
}

#[test]
fn a_birth_date_in_the_future_is_refused() {
    let fixture = BankFixture::new();
    let service = &fixture.bank.customer_service;
    let result = service.register(&registration("Ann", 2027, "NL"));
    assert!(result.unwrap_err().has("dob.future"));
}

#[test]
fn registration_trims_the_name_and_stores_the_customer() {
    let fixture = BankFixture::new();
    let service = &fixture.bank.customer_service;
    let customer = service
        .register(&registration("  Ann Smit ", 1990, "NL"))
        .unwrap();
    assert_eq!("Ann Smit", customer.name);
    assert!(fixture.bank.customers.get(customer.id).is_some());
}

#[test]
fn risk_review_raises_the_rating_of_deeply_overdrawn_customers() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec {
        income: dec!(100),
        ..CustomerSpec::default()
    });
    let accounts = &fixture.bank.account_service;
    let account = accounts
        .open(customer.id, "CUR", "EUR", dec!(1000))
        .unwrap();
    accounts.withdraw(account.id(), dec!(400), "x").unwrap();
    let reviewed = fixture.bank.customer_service.review_risk(customer.id);
    assert_eq!(RiskRating::Medium, reviewed.unwrap().risk);
}

#[test]
fn risk_review_lowers_medium_customers_in_good_standing() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec {
        segment: Segment::Business,
        ..CustomerSpec::default()
    });
    assert_eq!(RiskRating::Medium, customer.risk);
    let accounts = &fixture.bank.account_service;
    for product in ["CUR", "SAV"] {
        accounts
            .open(customer.id, product, "EUR", Decimal::ZERO)
            .unwrap();
    }

    let service = &fixture.bank.customer_service;
    let reviewed = service.review_risk(customer.id);
    assert_eq!(RiskRating::Low, reviewed.unwrap().risk);
    let unknown = service.review_risk(Uuid::new_v4());
    assert!(unknown.unwrap_err().has("customer.notFound"));
}
