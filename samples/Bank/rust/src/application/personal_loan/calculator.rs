//! Pricing and affordability of the personal loan product.

use rust_decimal::{Decimal, dec};

use crate::domain::RiskRating;

pub const BASE_APR: Decimal = dec!(0.0690);
pub const MIN_APR: Decimal = dec!(0.0450);
pub const MAX_APR: Decimal = dec!(0.1600);
pub const LONG_TERM_MONTHS: i32 = 60;
pub const MAX_DEBT_RATIO: Decimal = dec!(0.25);

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct AmortizationLine {
    pub month: i32,
    pub payment: Decimal,
    pub interest: Decimal,
    pub principal: Decimal,
    pub remaining: Decimal,
}

pub fn apr(risk: RiskRating, months: i32) -> Decimal {
    let margin = match risk {
        RiskRating::Low => Decimal::ZERO,
        RiskRating::Medium => dec!(0.015),
        RiskRating::High => dec!(0.04),
        RiskRating::Prohibited => dec!(0.08),
    };
    let mut apr = BASE_APR + margin;
    if months > LONG_TERM_MONTHS {
        apr += dec!(0.005);
    }

    apr.clamp(MIN_APR, MAX_APR)
}

pub fn monthly_payment(principal: Decimal, months: i32, annual_rate: Decimal) -> Decimal {
    if principal <= Decimal::ZERO || months <= 0 {
        return Decimal::ZERO;
    }

    if annual_rate == Decimal::ZERO {
        return (principal / Decimal::from(months)).round_dp(2);
    }

    let rate = annual_rate / dec!(12);
    let mut factor = Decimal::ONE;
    for _ in 0..months {
        factor *= Decimal::ONE + rate;
    }

    (principal * rate * factor / (factor - Decimal::ONE)).round_dp(2)
}

pub fn total_interest(principal: Decimal, months: i32, annual_rate: Decimal) -> Decimal {
    monthly_payment(principal, months, annual_rate) * Decimal::from(months) - principal
}

pub fn is_affordable(payment: Decimal, monthly_income: Decimal) -> bool {
    monthly_income > Decimal::ZERO && payment / monthly_income <= MAX_DEBT_RATIO
}

/// The instalments of a loan; the last one pays off what is left.
pub fn schedule(principal: Decimal, months: i32, annual_rate: Decimal) -> Vec<AmortizationLine> {
    let mut lines = Vec::new();
    let payment = monthly_payment(principal, months, annual_rate);
    let mut remaining = principal;
    for month in 1..=months {
        let interest = (remaining * annual_rate / dec!(12)).round_dp(2);
        let part = if month == months {
            remaining
        } else {
            payment - interest
        };
        remaining -= part;
        lines.push(AmortizationLine {
            month,
            payment: part + interest,
            interest,
            principal: part,
            remaining,
        });
    }

    lines
}
