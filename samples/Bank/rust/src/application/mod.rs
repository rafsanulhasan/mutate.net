//! The use cases of the bank, over ports that the infrastructure implements.

mod abstractions;
pub mod accounts;
pub mod car_loan;
pub mod checking;
pub mod compliance;
pub mod credit_card;
pub mod customers;
pub mod foreign_exchange;
pub mod fraud;
pub mod month_end;
pub mod mortgage;
pub mod payments;
pub mod personal_loan;
pub mod reporting;
pub mod rewards;
pub mod savings;
pub mod statements;
pub mod term_deposit;
pub mod transfers;
mod validation;

pub use abstractions::{
    AccountRepository, Clock, ContractRepository, CustomerRepository, ExchangeRates, Ledger,
    MonthEndParticipant, MonthEndResult, NotificationSender, ProductContract, store_of,
};
pub use validation::{Decision, ProductRequest, RiskSignals, Validator};
