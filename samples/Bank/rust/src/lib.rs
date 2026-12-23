//! A retail bank: customers, accounts, transfers and statements, twelve products, month-end processing and reporting.

pub mod application;
pub mod domain;
pub mod infrastructure;
mod wiring;

pub use wiring::Bank;
