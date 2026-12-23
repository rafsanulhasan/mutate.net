//! The payments product: risk scoring, charges, contracts and month-end.

pub mod calculator;
pub mod mapper;
mod service;
pub mod validator;

pub use service::{PRODUCT_CODE, PaymentsQuote, PaymentsService};
