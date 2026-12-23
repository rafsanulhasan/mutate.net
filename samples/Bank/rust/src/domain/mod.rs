//! The business rules, without any I/O.

mod accounts;
pub mod currencies;
mod customers;
pub mod dates;
mod error;
pub mod iban;
mod money;
pub mod products;
mod result;
pub mod text;

pub use accounts::{Account, AccountStatus, EntryKind, LedgerEntry};
pub use customers::{Customer, ProductTier, RiskRating, Segment};
pub use error::DomainError;
pub use money::Money;
pub use result::{Error, Errors, Result};
