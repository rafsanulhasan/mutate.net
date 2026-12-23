//! The foreign exchange product: risk scoring, charges, contracts and month-end.

pub mod calculator;
pub mod mapper;
mod service;
pub mod validator;

pub use service::{ForeignExchangeQuote, ForeignExchangeService, PRODUCT_CODE};
