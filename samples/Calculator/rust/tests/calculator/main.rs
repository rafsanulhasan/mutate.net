use calculator::{CalculatorError, Result};

mod arithmetic;
mod calculator_session;
mod expression;
mod number_bases;
mod statistics;
mod tokenizer;

/// Asserts equality to 12 decimals.
#[track_caller]
fn assert_close(expected: f64, actual: f64, what: &str) {
    assert!(
        (expected - actual).abs() < 1e-12,
        "{what}: expected {expected}, got {actual}"
    );
}

/// Asserts that the calculator refused, with this message.
#[track_caller]
fn assert_message<T: std::fmt::Debug + PartialEq>(expected: &str, result: Result<T>) {
    assert_eq!(Err(CalculatorError::new(expected)), result);
}
