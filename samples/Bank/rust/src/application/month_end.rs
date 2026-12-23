use std::sync::Arc;

use chrono::{Datelike, Days, NaiveDate, TimeDelta};
use rust_decimal::Decimal;

use super::{Clock, MonthEndParticipant, MonthEndResult};
use crate::domain::{DomainError, dates};

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct MonthEndReport {
    pub month_end: NaiveDate,
    pub products: Vec<MonthEndResult>,
    pub duration: TimeDelta,
}

impl MonthEndReport {
    pub fn total_credited(&self) -> Decimal {
        self.products.iter().map(|product| product.credited).sum()
    }

    pub fn total_charged(&self) -> Decimal {
        self.products.iter().map(|product| product.charged).sum()
    }

    pub fn contracts(&self) -> usize {
        self.products.iter().map(|product| product.contracts).sum()
    }

    /// The product with the largest net amount, in or out; the first one when some are equal.
    pub fn largest(&self) -> Option<&MonthEndResult> {
        // `max_by_key` keeps the last of equal items.
        self.products
            .iter()
            .rev()
            .max_by_key(|product| product.net().abs())
    }
}

/// Runs month-end processing over every product, one after the other.
pub struct MonthEndProcessor {
    participants: Vec<Arc<dyn MonthEndParticipant>>,
    clock: Arc<dyn Clock>,
}

impl MonthEndProcessor {
    pub fn new(participants: Vec<Arc<dyn MonthEndParticipant>>, clock: Arc<dyn Clock>) -> Self {
        Self {
            participants,
            clock,
        }
    }

    pub fn run(&self, month_end: NaiveDate) -> Result<MonthEndReport, DomainError> {
        if (month_end + Days::new(1)).day() != 1 {
            return Err(DomainError::rule(
                "Month-end processing runs on the last day of a month.",
            ));
        }

        let started = self.clock.now();
        let mut participants: Vec<_> = self.participants.iter().collect();
        participants.sort_by(|a, b| a.product().cmp(b.product()));
        let mut products = Vec::new();
        for participant in participants {
            products.push(participant.apply_month_end(month_end)?);
        }

        Ok(MonthEndReport {
            month_end,
            products,
            duration: self.clock.now() - started,
        })
    }
}

/// # Panics
///
/// When there is no such month.
pub fn last_day_of(year: i32, month: u32) -> NaiveDate {
    let first = NaiveDate::from_ymd_opt(year, month, 1).expect("the month must exist");
    dates::add_months(first, 1) - Days::new(1)
}
