//! Who may hold a fraud product, and on which terms.

use chrono::NaiveDate;
use rust_decimal::{Decimal, dec};

use crate::domain::{Customer, ProductTier, RiskRating, Segment};

const ALLOWED_COUNTRIES: [&str; 7] = ["NL", "BE", "DE", "FR", "LU", "IT", "ES"];

pub const MIN_AGE: i32 = 0;
pub const MAX_AGE: i32 = 150;

pub fn is_eligible(customer: &Customer, today: NaiveDate) -> bool {
    let age = customer.age_on(today);
    if age < MIN_AGE || age > MAX_AGE {
        return false;
    }

    if customer.risk == RiskRating::Prohibited {
        return false;
    }

    ALLOWED_COUNTRIES.contains(&customer.country.as_str())
}

pub fn tier_for(customer: &Customer, amount: Decimal) -> ProductTier {
    match customer.segment {
        Segment::Premier if amount >= dec!(20_000) => ProductTier::Gold,
        Segment::Premier => ProductTier::Silver,
        Segment::Business if amount >= dec!(40_000) => ProductTier::Gold,
        Segment::Business => ProductTier::Silver,
        Segment::Retail if amount >= dec!(5000) => ProductTier::Silver,
        Segment::Retail => ProductTier::Bronze,
    }
}

pub fn tier_discount(tier: ProductTier) -> Decimal {
    match tier {
        ProductTier::Gold => dec!(0.0100),
        ProductTier::Silver => dec!(0.0050),
        ProductTier::Bronze => Decimal::ZERO,
    }
}

pub fn needs_manual_review(customer: &Customer, amount: Decimal) -> bool {
    customer.risk == RiskRating::High
        || (customer.risk == RiskRating::Medium && amount > dec!(60_000))
}
