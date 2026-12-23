use bank::domain::Error;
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
mod mortgage;
mod payments;
mod personal_loan;
mod rewards;
mod savings;
mod term_deposit;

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
