use std::collections::BTreeMap;

use bank::Bank;
use bank::application::{MonthEndParticipant, MonthEndResult, ProductContract, ProductRequest};
use bank::domain::{DomainError, ProductTier, Result};
use chrono::NaiveDate;
use rust_decimal::Decimal;

pub const PRODUCT_CODES: [&str; 12] = [
    "SAV7", "CHE8", "TER11", "REW7", "MOR8", "PER12", "CAR7", "CRE10", "PAY8", "FRA5", "FOR15",
    "COM10",
];

/// One product through its public services, so that a journey can be told once and run for all twelve.
pub trait Product {
    fn open(&self, request: &ProductRequest) -> Result<ProductContract>;

    fn portfolio(&self) -> Decimal;

    fn tier_mix(&self) -> BTreeMap<ProductTier, usize>;

    fn month_end(&self, month_end: NaiveDate) -> Result<MonthEndResult, DomainError>;

    /// The contracts as customers see them.
    fn show(&self, contracts: &[ProductContract], today: NaiveDate) -> Vec<String>;
}

macro_rules! product {
    ($module:ident, $service:ident) => {
        impl Product for bank::application::$module::$service {
            fn open(&self, request: &ProductRequest) -> Result<ProductContract> {
                self.open(request)
            }

            fn portfolio(&self) -> Decimal {
                self.portfolio()
            }

            fn tier_mix(&self) -> BTreeMap<ProductTier, usize> {
                self.tier_mix()
            }

            fn month_end(&self, month_end: NaiveDate) -> Result<MonthEndResult, DomainError> {
                self.apply_month_end(month_end)
            }

            fn show(&self, contracts: &[ProductContract], today: NaiveDate) -> Vec<String> {
                bank::application::$module::mapper::to_views(contracts, today)
                    .into_iter()
                    .map(|view| {
                        let shown = [
                            view.reference,
                            view.amount,
                            view.rate,
                            view.tier,
                            view.term,
                            view.status,
                        ];
                        shown.join(" | ")
                    })
                    .collect()
            }
        }
    };
}

product!(savings, SavingsService);
product!(checking, CheckingService);
product!(term_deposit, TermDepositService);
product!(rewards, RewardsService);
product!(mortgage, MortgageService);
product!(personal_loan, PersonalLoanService);
product!(car_loan, CarLoanService);
product!(credit_card, CreditCardService);
product!(payments, PaymentsService);
product!(fraud, FraudService);
product!(foreign_exchange, ForeignExchangeService);
product!(compliance, ComplianceService);

pub fn product<'a>(bank: &'a Bank, code: &str) -> &'a dyn Product {
    match code {
        "SAV7" => &*bank.savings,
        "CHE8" => &*bank.checking,
        "TER11" => &*bank.term_deposit,
        "REW7" => &*bank.rewards,
        "MOR8" => &*bank.mortgage,
        "PER12" => &*bank.personal_loan,
        "CAR7" => &*bank.car_loan,
        "CRE10" => &*bank.credit_card,
        "PAY8" => &*bank.payments,
        "FRA5" => &*bank.fraud,
        "FOR15" => &*bank.foreign_exchange,
        "COM10" => &*bank.compliance,
        _ => panic!("no such product: {code}"),
    }
}
