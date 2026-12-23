use std::collections::BTreeMap;
use std::sync::Arc;

use chrono::{DateTime, NaiveDate, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

use crate::domain::{Account, Customer, DomainError, LedgerEntry, ProductTier, dates};

pub trait Clock: Send + Sync {
    fn now(&self) -> DateTime<Utc>;

    fn today(&self) -> NaiveDate {
        self.now().date_naive()
    }
}

pub trait CustomerRepository: Send + Sync {
    fn get(&self, id: Uuid) -> Option<Customer>;

    fn add(&self, customer: Customer);

    fn update(&self, customer: Customer);

    fn all(&self) -> Vec<Customer>;
}

pub trait AccountRepository: Send + Sync {
    fn get(&self, id: Uuid) -> Option<Arc<Account>>;

    fn add(&self, account: Arc<Account>);

    fn by_customer(&self, customer_id: Uuid) -> Vec<Arc<Account>>;

    fn all(&self) -> Vec<Arc<Account>>;
}

pub trait Ledger: Send + Sync {
    fn post(&self, entry: LedgerEntry);

    /// The bookings of an account, oldest first.
    fn for_account(&self, account_id: Uuid) -> Vec<LedgerEntry>;
}

pub trait NotificationSender: Send + Sync {
    fn send(&self, customer_id: Uuid, template: &str, values: BTreeMap<&'static str, String>);
}

pub trait ExchangeRates: Send + Sync {
    fn rate(&self, from: &str, to: &str) -> Option<Decimal>;
}

/// A product held by a customer, kept by the product's own repository.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ProductContract {
    pub id: Uuid,
    pub customer_id: Uuid,
    pub account_id: Uuid,
    pub product: String,
    pub amount: Decimal,
    pub term_months: i32,
    pub rate: Decimal,
    pub tier: ProductTier,
    pub starts_on: NaiveDate,
}

impl ProductContract {
    pub fn ends_on(&self) -> NaiveDate {
        if self.term_months == 0 {
            NaiveDate::MAX
        } else {
            dates::add_months(self.starts_on, self.term_months)
        }
    }

    pub fn is_active_on(&self, day: NaiveDate) -> bool {
        day >= self.starts_on && day < self.ends_on()
    }
}

pub trait ContractRepository: Send + Sync {
    fn product(&self) -> &str;

    fn add(&self, contract: ProductContract);

    fn all(&self) -> Vec<ProductContract>;

    fn by_customer(&self, customer_id: Uuid) -> Vec<ProductContract>;
}

/// The contract store of a product.
///
/// # Panics
///
/// When no store keeps that product: the bank is not wired as it should be.
pub fn store_of(
    stores: &[Arc<dyn ContractRepository>],
    product: &str,
) -> Arc<dyn ContractRepository> {
    let store = stores.iter().find(|store| store.product() == product);
    Arc::clone(store.unwrap_or_else(|| panic!("no contract store for {product}")))
}

/// A product that takes part in month-end processing.
pub trait MonthEndParticipant: Send + Sync {
    fn product(&self) -> &str;

    fn apply_month_end(&self, month_end: NaiveDate) -> Result<MonthEndResult, DomainError>;
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct MonthEndResult {
    pub product: String,
    pub contracts: usize,
    pub credited: Decimal,
    pub charged: Decimal,
}

impl MonthEndResult {
    pub fn net(&self) -> Decimal {
        self.credited - self.charged
    }
}
