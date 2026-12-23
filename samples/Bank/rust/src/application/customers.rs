use std::sync::Arc;

use chrono::{Datelike, NaiveDate};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::{AccountRepository, Clock, CustomerRepository, Validator};
use crate::domain::{Customer, Error, Result, RiskRating, Segment};

const SANCTIONED_COUNTRIES: [&str; 2] = ["XX", "ZZ"];

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RegisterCustomer {
    pub name: String,
    pub date_of_birth: NaiveDate,
    pub country: String,
    pub segment: Segment,
    pub monthly_income: Decimal,
}

pub fn register_customer_validator() -> Validator<RegisterCustomer> {
    Validator::new()
        .rule(
            |r: &RegisterCustomer| !r.name.trim().is_empty(),
            "name.required",
            "A name is required.",
        )
        .rule(
            |r| r.name.chars().count() <= 100,
            "name.length",
            "The name is too long.",
        )
        .rule(
            |r| r.country.chars().count() == 2 && r.country.chars().all(char::is_uppercase),
            "country.format",
            "Use a two-letter country code.",
        )
        .rule(
            |r| !SANCTIONED_COUNTRIES.contains(&r.country.as_str()),
            "country.sanctioned",
            "The bank does not serve this country.",
        )
        .rule(
            |r| r.monthly_income >= Decimal::ZERO,
            "income.negative",
            "The income cannot be negative.",
        )
        .rule(
            |r| r.date_of_birth.year() >= 1900,
            "dob.range",
            "The date of birth is not plausible.",
        )
}

/// Registers customers and keeps their risk rating.
pub struct CustomerService {
    customers: Arc<dyn CustomerRepository>,
    accounts: Arc<dyn AccountRepository>,
    validator: Validator<RegisterCustomer>,
    clock: Arc<dyn Clock>,
}

impl CustomerService {
    pub fn new(
        customers: Arc<dyn CustomerRepository>,
        accounts: Arc<dyn AccountRepository>,
        clock: Arc<dyn Clock>,
    ) -> Self {
        Self {
            customers,
            accounts,
            validator: register_customer_validator(),
            clock,
        }
    }

    pub fn register(&self, request: &RegisterCustomer) -> Result<Customer> {
        let errors = self.validator.validate(request);
        if !errors.is_empty() {
            return Err(errors.into());
        }

        if request.date_of_birth > self.clock.today() {
            return Err(Error::new("dob.future", "The date of birth is in the future.").into());
        }

        let customer = Customer {
            id: Uuid::new_v4(),
            name: request.name.trim().to_string(),
            date_of_birth: request.date_of_birth,
            country: request.country.clone(),
            risk: initial_risk(request),
            segment: request.segment,
            monthly_income: request.monthly_income,
        };
        self.customers.add(customer.clone());
        Ok(customer)
    }

    pub fn review_risk(&self, customer_id: Uuid) -> Result<Customer> {
        let Some(customer) = self.customers.get(customer_id) else {
            return Err(Error::not_found("customer").into());
        };

        let held = self.accounts.by_customer(customer_id);
        let overdrawn: Decimal = held
            .iter()
            .map(|account| account.balance())
            .filter(|&balance| balance < Decimal::ZERO)
            .map(|balance| -balance)
            .sum();
        let mut rating = customer.risk;
        if overdrawn > customer.monthly_income * dec!(3) && rating < RiskRating::High {
            rating = rating.raised();
        } else if overdrawn == Decimal::ZERO && held.len() >= 2 && rating == RiskRating::Medium {
            rating = RiskRating::Low;
        }

        let updated = Customer {
            risk: rating,
            ..customer
        };
        self.customers.update(updated.clone());
        Ok(updated)
    }
}

/// The rating a customer starts with, from points for country, segment and income.
pub fn initial_risk(request: &RegisterCustomer) -> RiskRating {
    let mut points = 0;
    if !["NL", "BE", "DE", "LU"].contains(&request.country.as_str()) {
        points += 2;
    }

    if request.segment == Segment::Business {
        points += 1;
    }

    if request.monthly_income == Decimal::ZERO {
        points += 1;
    } else if request.monthly_income > dec!(50_000) {
        points += 2;
    }

    match points {
        0 => RiskRating::Low,
        1 | 2 => RiskRating::Medium,
        _ => RiskRating::High,
    }
}
