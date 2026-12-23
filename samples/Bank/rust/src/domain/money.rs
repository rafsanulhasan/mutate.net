use std::fmt;

use rust_decimal::Decimal;

use super::{DomainError, currencies, text};

/// An amount in one currency.
///
/// Combining and comparing amounts fails when their currencies differ, so `Money` has methods for it and
/// leaves the operator traits alone.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Money {
    pub amount: Decimal,
    pub currency: String,
}

impl Money {
    pub fn new(amount: Decimal, currency: impl Into<String>) -> Self {
        Self {
            amount,
            currency: currency.into(),
        }
    }

    pub fn zero(currency: impl Into<String>) -> Self {
        Self::new(Decimal::ZERO, currency)
    }

    pub fn is_zero(&self) -> bool {
        self.amount == Decimal::ZERO
    }

    pub fn is_negative(&self) -> bool {
        self.amount < Decimal::ZERO
    }

    pub fn plus(&self, other: &Self) -> Result<Self, DomainError> {
        self.ensure_same_currency(other)?;
        Ok(self.with_amount(self.amount + other.amount))
    }

    pub fn minus(&self, other: &Self) -> Result<Self, DomainError> {
        self.ensure_same_currency(other)?;
        Ok(self.with_amount(self.amount - other.amount))
    }

    pub fn is_more_than(&self, other: &Self) -> Result<bool, DomainError> {
        self.ensure_same_currency(other)?;
        Ok(self.amount > other.amount)
    }

    pub fn is_less_than(&self, other: &Self) -> Result<bool, DomainError> {
        self.ensure_same_currency(other)?;
        Ok(self.amount < other.amount)
    }

    pub fn is_at_least(&self, other: &Self) -> Result<bool, DomainError> {
        Ok(!self.is_less_than(other)?)
    }

    pub fn is_at_most(&self, other: &Self) -> Result<bool, DomainError> {
        Ok(!self.is_more_than(other)?)
    }

    pub fn times(&self, factor: Decimal) -> Self {
        self.with_amount(self.amount * factor)
    }

    /// Rounds to the decimals of the currency, halves to even.
    pub fn round(&self) -> Self {
        self.with_amount(
            self.amount
                .round_dp(currencies::decimal_places(&self.currency)),
        )
    }

    pub fn negate(&self) -> Self {
        self.with_amount(-self.amount)
    }

    pub fn abs(&self) -> Self {
        if self.amount < Decimal::ZERO {
            self.negate()
        } else {
            self.clone()
        }
    }

    fn with_amount(&self, amount: Decimal) -> Self {
        Self::new(amount, self.currency.clone())
    }

    fn ensure_same_currency(&self, other: &Self) -> Result<(), DomainError> {
        if self.currency != other.currency {
            return Err(DomainError::CurrencyMismatch {
                left: self.currency.clone(),
                right: other.currency.clone(),
            });
        }

        Ok(())
    }
}

impl fmt::Display for Money {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let places = currencies::decimal_places(&self.currency);
        write!(
            f,
            "{} {}",
            text::grouped(self.amount, places),
            self.currency
        )
    }
}
