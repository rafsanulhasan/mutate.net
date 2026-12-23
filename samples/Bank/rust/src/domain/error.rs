use std::fmt;

use rust_decimal::Decimal;
use uuid::Uuid;

use super::AccountStatus;

/// A broken business rule.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum DomainError {
    /// A rule without a case of its own, explained by its message.
    Rule(String),
    /// An account cannot cover a debit.
    InsufficientFunds {
        account: Uuid,
        requested: Decimal,
        available: Decimal,
    },
    /// An operation needs an account that is not open.
    AccountNotOpen {
        account: Uuid,
        status: AccountStatus,
    },
    /// Amounts in different currencies are combined.
    CurrencyMismatch { left: String, right: String },
}

impl DomainError {
    pub fn rule(message: impl Into<String>) -> Self {
        Self::Rule(message.into())
    }
}

impl fmt::Display for DomainError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Rule(message) => f.write_str(message),
            Self::InsufficientFunds {
                account,
                requested,
                available,
            } => write!(
                f,
                "Account {account} has {available} available, {requested} requested."
            ),
            Self::AccountNotOpen { account, status } => {
                write!(f, "Account {account} is {status}.")
            }
            Self::CurrencyMismatch { left, right } => {
                write!(f, "Cannot combine {left} and {right}.")
            }
        }
    }
}

impl std::error::Error for DomainError {}
