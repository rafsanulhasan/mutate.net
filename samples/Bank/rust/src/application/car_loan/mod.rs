//! The car loan product: pricing, affordability, contracts and month-end.

pub mod calculator;
pub mod mapper;
mod service;
pub mod validator;

pub use service::{CarLoanQuote, CarLoanService, PRODUCT_CODE};
