//! The checking product: interest, fees, contracts and month-end.

pub mod calculator;
pub mod mapper;
mod service;
pub mod validator;

pub use service::{CheckingQuote, CheckingService, PRODUCT_CODE};
