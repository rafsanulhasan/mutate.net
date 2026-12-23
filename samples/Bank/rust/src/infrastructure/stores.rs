use std::collections::{BTreeMap, HashMap};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};
use std::thread;
use std::time::Duration;

use chrono::{DateTime, Utc};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::InfrastructureOptions;
use crate::application::{
    AccountRepository, Clock, ContractRepository, CustomerRepository, ExchangeRates, Ledger,
    NotificationSender, ProductContract,
};
use crate::domain::{Account, Customer, LedgerEntry};

fn lock<T>(mutex: &Mutex<T>) -> MutexGuard<'_, T> {
    mutex.lock().unwrap_or_else(PoisonError::into_inner)
}

/// A thread-safe in-memory table with an optional simulated latency.
struct InMemoryStore<T> {
    items: Mutex<HashMap<Uuid, T>>,
    latency: Duration,
}

impl<T: Clone> InMemoryStore<T> {
    fn new(options: &InfrastructureOptions) -> Self {
        Self {
            items: Mutex::new(HashMap::new()),
            latency: options.latency,
        }
    }

    fn delay(&self) {
        if self.latency > Duration::ZERO {
            thread::sleep(self.latency);
        }
    }

    fn find(&self, id: Uuid) -> Option<T> {
        self.delay();
        lock(&self.items).get(&id).cloned()
    }

    fn put(&self, id: Uuid, item: T) {
        self.delay();
        lock(&self.items).insert(id, item);
    }

    fn filter(&self, matches: impl Fn(&T) -> bool) -> Vec<T> {
        self.delay();
        let items = lock(&self.items);
        items
            .values()
            .filter(|item| matches(item))
            .cloned()
            .collect()
    }
}

pub struct InMemoryCustomerRepository {
    store: InMemoryStore<Customer>,
}

impl InMemoryCustomerRepository {
    pub fn new(options: &InfrastructureOptions) -> Self {
        Self {
            store: InMemoryStore::new(options),
        }
    }
}

impl CustomerRepository for InMemoryCustomerRepository {
    fn get(&self, id: Uuid) -> Option<Customer> {
        self.store.find(id)
    }

    fn add(&self, customer: Customer) {
        self.store.put(customer.id, customer);
    }

    fn update(&self, customer: Customer) {
        self.store.put(customer.id, customer);
    }

    fn all(&self) -> Vec<Customer> {
        self.store.filter(|_| true)
    }
}

pub struct InMemoryAccountRepository {
    store: InMemoryStore<Arc<Account>>,
}

impl InMemoryAccountRepository {
    pub fn new(options: &InfrastructureOptions) -> Self {
        Self {
            store: InMemoryStore::new(options),
        }
    }
}

impl AccountRepository for InMemoryAccountRepository {
    fn get(&self, id: Uuid) -> Option<Arc<Account>> {
        self.store.find(id)
    }

    fn add(&self, account: Arc<Account>) {
        self.store.put(account.id(), account);
    }

    fn by_customer(&self, customer_id: Uuid) -> Vec<Arc<Account>> {
        self.store
            .filter(|account| account.customer_id() == customer_id)
    }

    fn all(&self) -> Vec<Arc<Account>> {
        self.store.filter(|_| true)
    }
}

pub struct InMemoryLedger {
    store: InMemoryStore<LedgerEntry>,
}

impl InMemoryLedger {
    pub fn new(options: &InfrastructureOptions) -> Self {
        Self {
            store: InMemoryStore::new(options),
        }
    }
}

impl Ledger for InMemoryLedger {
    fn post(&self, entry: LedgerEntry) {
        self.store.put(entry.id, entry);
    }

    fn for_account(&self, account_id: Uuid) -> Vec<LedgerEntry> {
        let mut entries = self.store.filter(|entry| entry.account_id == account_id);
        entries.sort_by_key(|entry| entry.booked_at);
        entries
    }
}

pub struct InMemoryContractRepository {
    product: String,
    store: InMemoryStore<ProductContract>,
}

impl InMemoryContractRepository {
    pub fn new(product: impl Into<String>, options: &InfrastructureOptions) -> Self {
        Self {
            product: product.into(),
            store: InMemoryStore::new(options),
        }
    }
}

impl ContractRepository for InMemoryContractRepository {
    fn product(&self) -> &str {
        &self.product
    }

    fn add(&self, contract: ProductContract) {
        self.store.put(contract.id, contract);
    }

    fn all(&self) -> Vec<ProductContract> {
        self.store.filter(|_| true)
    }

    fn by_customer(&self, customer_id: Uuid) -> Vec<ProductContract> {
        self.store
            .filter(|contract| contract.customer_id == customer_id)
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Notification {
    pub customer_id: Uuid,
    pub template: String,
    pub values: BTreeMap<&'static str, String>,
}

/// Keeps sent notifications, so tests and the back office can read them.
#[derive(Default)]
pub struct InMemoryNotificationSender {
    sent: Mutex<Vec<Notification>>,
}

impl InMemoryNotificationSender {
    pub fn sent(&self) -> Vec<Notification> {
        lock(&self.sent).clone()
    }
}

impl NotificationSender for InMemoryNotificationSender {
    fn send(&self, customer_id: Uuid, template: &str, values: BTreeMap<&'static str, String>) {
        lock(&self.sent).push(Notification {
            customer_id,
            template: template.to_string(),
            values,
        });
    }
}

const TO_EURO: [(&str, Decimal); 5] = [
    ("USD", dec!(0.92)),
    ("GBP", dec!(1.17)),
    ("CHF", dec!(1.05)),
    ("SEK", dec!(0.087)),
    ("JPY", dec!(0.0061)),
];

fn to_euro(currency: &str) -> Option<Decimal> {
    TO_EURO
        .iter()
        .find(|&&(code, _)| code == currency)
        .map(|&(_, rate)| rate)
}

pub struct StaticExchangeRates;

impl ExchangeRates for StaticExchangeRates {
    fn rate(&self, from: &str, to: &str) -> Option<Decimal> {
        if from == to {
            return Some(Decimal::ONE);
        }

        match (to_euro(from), to_euro(to)) {
            (Some(rate), _) if to == "EUR" => Some(rate),
            (_, Some(rate)) if from == "EUR" => Some((Decimal::ONE / rate).round_dp(6)),
            (Some(a), Some(b)) => Some((a / b).round_dp(6)),
            _ => None,
        }
    }
}

/// The system clock, unless the options fix it.
pub struct SystemClock {
    fixed_now: Option<DateTime<Utc>>,
}

impl SystemClock {
    pub fn new(options: &InfrastructureOptions) -> Self {
        Self {
            fixed_now: options.fixed_now,
        }
    }
}

impl Clock for SystemClock {
    fn now(&self) -> DateTime<Utc> {
        self.fixed_now.unwrap_or_else(Utc::now)
    }
}
