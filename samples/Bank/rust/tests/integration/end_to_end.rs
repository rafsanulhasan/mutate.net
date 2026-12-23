//! Whole-bank scenarios: every product opened for a customer, then month-end and reporting over all of them.

use bank::application::ProductRequest;
use bank::application::month_end::last_day_of;
use bank::domain::{Customer, DomainError, RiskRating};
use chrono::NaiveDate;
use rust_decimal::{Decimal, dec};

use crate::fixture::{BankFixture, CustomerSpec, TODAY};

fn customer_with_every_product(fixture: &BankFixture) -> Customer {
    let customer = fixture.new_customer(CustomerSpec {
        income: dec!(6000),
        ..CustomerSpec::default()
    });
    let request = |amount, term| ProductRequest::new(customer.id, amount, term, "EUR");
    let bank = &fixture.bank;
    bank.savings.open(&request(dec!(2000), 0)).unwrap();
    bank.checking.open(&request(dec!(2000), 0)).unwrap();
    bank.term_deposit.open(&request(dec!(2000), 12)).unwrap();
    bank.rewards.open(&request(dec!(2000), 0)).unwrap();
    bank.mortgage.open(&request(dec!(2000), 60)).unwrap();
    bank.personal_loan.open(&request(dec!(2000), 36)).unwrap();
    bank.car_loan.open(&request(dec!(2000), 36)).unwrap();
    bank.credit_card.open(&request(dec!(2000), 36)).unwrap();
    bank.payments.open(&request(dec!(500), 0)).unwrap();
    bank.fraud.open(&request(dec!(500), 0)).unwrap();
    bank.foreign_exchange.open(&request(dec!(500), 0)).unwrap();
    bank.compliance.open(&request(dec!(500), 0)).unwrap();
    customer
}

#[test]
fn month_end_processes_every_product() {
    let fixture = BankFixture::end_to_end();
    customer_with_every_product(&fixture);
    let report = fixture.bank.month_end.run(last_day_of(2026, 6)).unwrap();
    assert_eq!(12, report.products.len());
    assert!(report.contracts() >= 12);
    assert!(report.total_credited() > Decimal::ZERO);
    assert!(report.total_charged() > Decimal::ZERO);
    assert!(report.largest().is_some());
    assert!(report.products.is_sorted_by_key(|result| &result.product));
}

#[test]
fn reporting_shows_exposure_per_product_and_risk() {
    let fixture = BankFixture::end_to_end();
    let customer = customer_with_every_product(&fixture);
    let reporting = &fixture.bank.reporting;
    let exposure = reporting.exposure();
    assert_eq!(12, exposure.len());
    for line in &exposure {
        assert!(
            line.amount > Decimal::ZERO && line.contracts > 0,
            "{line:?}"
        );
    }

    assert!(reporting.exposure_by_risk()[&RiskRating::Low] > Decimal::ZERO);
    let top = reporting.top_customers(3);
    assert_eq!(3, top.len());
    assert!(top[0].1 >= top[1].1);
    let all = reporting.top_customers(1000);
    assert!(all.iter().any(|&(id, _)| id == customer.id));
}

#[test]
fn month_end_is_refused_mid_month() {
    let fixture = BankFixture::end_to_end();
    let refused = fixture.bank.month_end.run(TODAY);
    assert!(matches!(refused, Err(DomainError::Rule(_))), "{refused:?}");
}

#[test]
fn last_day_of_a_month() {
    for (year, month, day) in [(2026, 2, 28), (2028, 2, 29), (2026, 12, 31)] {
        let expected = NaiveDate::from_ymd_opt(year, month, day).unwrap();
        assert_eq!(expected, last_day_of(year, month));
    }
}
