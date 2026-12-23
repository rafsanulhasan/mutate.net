use calculator::{CalculatorError, Result};

mod calculator_session;
mod worksheet;

/// Asserts that the calculator refused, with this message.
#[track_caller]
fn assert_message<T: std::fmt::Debug + PartialEq>(expected: &str, result: Result<T>) {
    assert_eq!(Err(CalculatorError::new(expected)), result);
}
