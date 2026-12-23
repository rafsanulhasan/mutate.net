//! The personal loan product: pricing, affordability, contracts and month-end.

pub mod calculator;
pub mod mapper;
mod service;
pub mod validator;

pub use service::{PRODUCT_CODE, PersonalLoanQuote, PersonalLoanService};
