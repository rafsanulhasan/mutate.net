use std::time::Duration;

use bank::Bank;
use bank::application::ProductRequest;
use bank::application::customers::RegisterCustomer;
use bank::domain::{Customer, Segment};
use bank::infrastructure::InfrastructureOptions;
use chrono::{DateTime, NaiveDate, NaiveTime, Utc};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

pub const TODAY: NaiveDate = NaiveDate::from_ymd_opt(2026, 6, 15).unwrap();
pub const NOW: DateTime<Utc> = TODAY
    .and_time(NaiveTime::from_hms_opt(10, 0, 0).unwrap())
    .and_utc();

/// A bank over the in-memory infrastructure. Every test has its own, so tests do not see each other's bookings.
pub struct BankFixture {
    pub bank: Bank,
}

/// What matters of a customer to a test; the default is an adult Dutch retail customer.
pub struct CustomerSpec {
    pub country: &'static str,
    pub segment: Segment,
    pub income: Decimal,
    pub birth_year: i32,
}

impl Default for CustomerSpec {
    fn default() -> Self {
        Self {
            country: "NL",
            segment: Segment::Retail,
            income: dec!(4000),
            birth_year: 1985,
        }
    }
}

impl BankFixture {
    /// A bank seeded with a small book of customers and products.
    pub fn new() -> Self {
        Self::with_latency(Duration::ZERO).seeded()
    }

    /// A bank with nothing in it.
    pub fn empty() -> Self {
        Self::with_latency(Duration::ZERO)
    }

    /// An empty bank with a database-like delay on every repository call, for tests of 50 to 200 ms.
    pub fn slow() -> Self {
        Self::with_latency(Duration::from_millis(12))
    }

    /// For end-to-end tests that open every product: seeded, with a short delay, as against a local database.
    pub fn end_to_end() -> Self {
        Self::with_latency(Duration::from_millis(2)).seeded()
    }

    fn with_latency(latency: Duration) -> Self {
        let bank = Bank::new(InfrastructureOptions {
            latency,
            fixed_now: Some(NOW),
        });
        Self { bank }
    }

    fn seeded(self) -> Self {
        for i in 0..6 {
            let customer = self.new_customer(CustomerSpec {
                segment: if i % 3 == 0 {
                    Segment::Premier
                } else {
                    Segment::Retail
                },
                income: dec!(3000) + Decimal::from(i * 500),
                ..CustomerSpec::default()
            });
            let amount = dec!(1500) + Decimal::from(i * 1000);
            let savings = ProductRequest::new(customer.id, amount, 0, "EUR");
            self.bank.savings.open(&savings).unwrap();
            let payments = ProductRequest::new(customer.id, dec!(250), 0, "EUR");
            self.bank.payments.open(&payments).unwrap();
        }

        self
    }

    pub fn new_customer(&self, spec: CustomerSpec) -> Customer {
        let request = RegisterCustomer {
            name: format!("Customer {}", Uuid::new_v4()),
            date_of_birth: NaiveDate::from_ymd_opt(spec.birth_year, 3, 1).unwrap(),
            country: spec.country.to_string(),
            segment: spec.segment,
            monthly_income: spec.income,
        };
        self.bank.customer_service.register(&request).unwrap()
    }

    pub fn was_notified(&self, customer_id: Uuid, template: &str) -> bool {
        self.bank
            .notifications
            .sent()
            .iter()
            .any(|sent| sent.customer_id == customer_id && sent.template == template)
    }
}
