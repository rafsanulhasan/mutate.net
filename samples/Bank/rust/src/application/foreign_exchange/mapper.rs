use std::cmp::Reverse;

use chrono::NaiveDate;

use crate::application::ProductContract;
use crate::domain::text;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ForeignExchangeView {
    pub reference: String,
    pub amount: String,
    pub rate: String,
    pub tier: String,
    pub term: String,
    pub status: String,
}

pub fn to_view(contract: &ProductContract, today: NaiveDate) -> ForeignExchangeView {
    let years = contract.term_months / 12;
    let months = contract.term_months % 12;
    let term = match contract.term_months {
        0 => "open-ended".to_string(),
        1 => "1 month".to_string(),
        term if term < 12 => format!("{term} months"),
        _ if months == 0 => format!("{years} years"),
        _ => format!("{years} years {months} months"),
    };
    let status = if contract.is_active_on(today) {
        "active"
    } else if today < contract.starts_on {
        "pending"
    } else {
        "ended"
    };
    let id = contract.id.simple().to_string().to_uppercase();
    ForeignExchangeView {
        reference: format!("FOR15-{}", &id[..8]),
        amount: text::grouped(contract.amount, 2),
        rate: text::percent(contract.rate),
        tier: contract.tier.to_string().to_lowercase(),
        term,
        status: status.to_string(),
    }
}

/// The views from large to small amounts, and then from old to new.
pub fn to_views(contracts: &[ProductContract], today: NaiveDate) -> Vec<ForeignExchangeView> {
    let mut sorted: Vec<&ProductContract> = contracts.iter().collect();
    sorted.sort_by_key(|contract| (Reverse(contract.amount), contract.starts_on));
    sorted
        .into_iter()
        .map(|contract| to_view(contract, today))
        .collect()
}
