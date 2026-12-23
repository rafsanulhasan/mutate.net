use rust_decimal::Decimal;
use uuid::Uuid;

use crate::domain::Error;

struct Rule<T> {
    holds: fn(&T) -> bool,
    error: Error,
}

/// A list of rules over a request; each broken rule is an error with a code.
pub struct Validator<T> {
    rules: Vec<Rule<T>>,
}

impl<T> Validator<T> {
    pub fn new() -> Self {
        Self { rules: Vec::new() }
    }

    /// Adds a rule, for building a validator in one chain.
    pub fn rule(mut self, holds: fn(&T) -> bool, code: &str, message: impl Into<String>) -> Self {
        self.rules.push(Rule {
            holds,
            error: Error::new(code, message),
        });
        self
    }

    pub fn validate(&self, request: &T) -> Vec<Error> {
        let mut errors = Vec::new();
        for rule in &self.rules {
            if !(rule.holds)(request) {
                errors.push(rule.error.clone());
            }
        }

        errors
    }

    pub fn is_valid(&self, request: &T) -> bool {
        self.validate(request).is_empty()
    }
}

impl<T> Default for Validator<T> {
    fn default() -> Self {
        Self::new()
    }
}

/// A request for a product.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ProductRequest {
    pub customer_id: Uuid,
    pub amount: Decimal,
    pub term_months: i32,
    pub currency: String,
    pub purpose: Option<String>,
}

impl ProductRequest {
    /// A request without a stated purpose.
    pub fn new(
        customer_id: Uuid,
        amount: Decimal,
        term_months: i32,
        currency: impl Into<String>,
    ) -> Self {
        Self {
            customer_id,
            amount,
            term_months,
            currency: currency.into(),
            purpose: None,
        }
    }
}

/// Signals a scoring product weighs.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RiskSignals {
    pub amount: Decimal,
    pub country_mismatch: bool,
    pub new_device: bool,
    pub recent_attempts: i32,
    pub account_age_days: i64,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum Decision {
    Approve,
    Review,
    Block,
}
