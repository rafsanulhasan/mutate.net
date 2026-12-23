//! Tests of the services over the in-memory repositories, up to the whole bank.

use rust_decimal::Decimal;

mod car_loan;
mod checking;
mod compliance;
mod core;
mod credit_card;
mod end_to_end;
mod fixture;
mod foreign_exchange;
mod fraud;
mod journeys;
mod mortgage;
mod payments;
mod personal_loan;
mod rewards;
mod savings;
mod term_deposit;

#[track_caller]
fn assert_in_range(actual: Decimal, low: Decimal, high: Decimal) {
    assert!(
        actual >= low && actual <= high,
        "{actual} is not in {low} to {high}"
    );
}
