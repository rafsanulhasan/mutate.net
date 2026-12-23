use std::fmt;

use chrono::{Datelike, NaiveDate};
use rust_decimal::Decimal;
use uuid::Uuid;

use super::dates;

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum RiskRating {
    Low,
    Medium,
    High,
    Prohibited,
}

impl RiskRating {
    /// The next rating up.
    pub fn raised(self) -> Self {
        match self {
            Self::Low => Self::Medium,
            Self::Medium => Self::High,
            Self::High | Self::Prohibited => Self::Prohibited,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Segment {
    Retail,
    Premier,
    Business,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum ProductTier {
    Bronze,
    Silver,
    Gold,
}

impl fmt::Display for ProductTier {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        fmt::Debug::fmt(self, f)
    }
}

/// A customer of the bank.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Customer {
    pub id: Uuid,
    pub name: String,
    pub date_of_birth: NaiveDate,
    pub country: String,
    pub risk: RiskRating,
    pub segment: Segment,
    pub monthly_income: Decimal,
}

impl Customer {
    pub fn age_on(&self, today: NaiveDate) -> i32 {
        let mut age = today.year() - self.date_of_birth.year();
        if self.date_of_birth > dates::add_years(today, -age) {
            age -= 1;
        }

        age
    }

    pub fn is_adult_on(&self, today: NaiveDate) -> bool {
        self.age_on(today) >= 18
    }

    pub fn display_name(&self) -> String {
        if self.segment == Segment::Business {
            format!("{} (business)", self.name)
        } else {
            self.name.clone()
        }
    }
}
