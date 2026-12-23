use std::error::Error;
use std::fmt;

/// An expression or operation the calculator cannot work out; the message is meant for its user.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CalculatorError {
    message: String,
}

pub type Result<T> = std::result::Result<T, CalculatorError>;

impl CalculatorError {
    pub fn new(message: impl Into<String>) -> Self {
        Self {
            message: message.into(),
        }
    }
}

impl fmt::Display for CalculatorError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message)
    }
}

impl Error for CalculatorError {}
