use std::cmp::Reverse;
use std::collections::{BTreeMap, HashMap};
use std::sync::Arc;

use rust_decimal::Decimal;
use uuid::Uuid;

use super::{Clock, ContractRepository, CustomerRepository};
use crate::domain::RiskRating;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ExposureLine {
    pub product: String,
    pub contracts: usize,
    pub amount: Decimal,
    pub average_rate: Decimal,
}

/// Portfolio figures across products, for management reports.
pub struct ReportingService {
    stores: Vec<Arc<dyn ContractRepository>>,
    customers: Arc<dyn CustomerRepository>,
    clock: Arc<dyn Clock>,
}

impl ReportingService {
    pub fn new(
        stores: Vec<Arc<dyn ContractRepository>>,
        customers: Arc<dyn CustomerRepository>,
        clock: Arc<dyn Clock>,
    ) -> Self {
        Self {
            stores,
            customers,
            clock,
        }
    }

    pub fn exposure(&self) -> Vec<ExposureLine> {
        let today = self.clock.today();
        let mut stores: Vec<_> = self.stores.iter().collect();
        stores.sort_by(|a, b| a.product().cmp(b.product()));
        let mut lines = Vec::new();
        for store in stores {
            let mut active = store.all();
            active.retain(|contract| contract.is_active_on(today));
            if active.is_empty() {
                continue;
            }

            let amount: Decimal = active.iter().map(|contract| contract.amount).sum();
            let weighted = if amount == Decimal::ZERO {
                Decimal::ZERO
            } else {
                let interest: Decimal = active
                    .iter()
                    .map(|contract| contract.rate * contract.amount)
                    .sum();
                interest / amount
            };
            lines.push(ExposureLine {
                product: store.product().to_string(),
                contracts: active.len(),
                amount,
                average_rate: weighted.round_dp(4),
            });
        }

        lines
    }

    /// What is outstanding per risk rating; contracts of unknown customers count as high risk.
    pub fn exposure_by_risk(&self) -> BTreeMap<RiskRating, Decimal> {
        let risk: HashMap<Uuid, RiskRating> = self
            .customers
            .all()
            .into_iter()
            .map(|customer| (customer.id, customer.risk))
            .collect();
        let mut totals = BTreeMap::new();
        for store in &self.stores {
            for contract in store.all() {
                let rating = risk
                    .get(&contract.customer_id)
                    .copied()
                    .unwrap_or(RiskRating::High);
                *totals.entry(rating).or_insert(Decimal::ZERO) += contract.amount;
            }
        }

        totals
    }

    /// The customers with the largest total amounts, largest first.
    ///
    /// # Panics
    ///
    /// When `count` is zero.
    pub fn top_customers(&self, count: usize) -> Vec<(Uuid, Decimal)> {
        assert!(count > 0, "ask for at least one customer");
        let mut amounts: HashMap<Uuid, Decimal> = HashMap::new();
        for store in &self.stores {
            for contract in store.all() {
                *amounts.entry(contract.customer_id).or_default() += contract.amount;
            }
        }

        let mut top: Vec<(Uuid, Decimal)> = amounts.into_iter().collect();
        top.sort_by_key(|&(customer, amount)| (Reverse(amount), customer));
        top.truncate(count);
        top
    }
}
