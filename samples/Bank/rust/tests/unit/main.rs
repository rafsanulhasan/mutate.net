//! Tests of one part at a time: no repositories, no services.

use bank::domain::Error;
use chrono::NaiveDate;
use rust_decimal::Decimal;

mod car_loan;
mod checking;
mod compliance;
mod credit_card;
mod domain;
mod foreign_exchange;
mod fraud;
mod mortgage;
mod payments;
mod personal_loan;
mod rewards;
mod savings;
mod term_deposit;

const TODAY: NaiveDate = NaiveDate::from_ymd_opt(2026, 6, 15).unwrap();

fn codes(errors: &[Error]) -> Vec<&str> {
    errors.iter().map(|error| error.code.as_str()).collect()
}

#[track_caller]
fn assert_in_range(actual: Decimal, low: Decimal, high: Decimal) {
    assert!(
        actual >= low && actual <= high,
        "{actual} is not in {low} to {high}"
    );
}
