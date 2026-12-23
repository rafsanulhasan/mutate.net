use std::collections::BTreeMap;
use std::sync::Arc;

use chrono::NaiveDate;
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::calculator;
use super::validator::personal_loan_validator;
use crate::application::{
    AccountRepository, Clock, ContractRepository, CustomerRepository, Ledger, MonthEndParticipant,
    MonthEndResult, NotificationSender, ProductContract, ProductRequest, Validator, store_of,
};
use crate::domain::products::personal_loan;
use crate::domain::{
    Account, AccountStatus, DomainError, EntryKind, Error, LedgerEntry, ProductTier, Result, text,
};

pub const PRODUCT_CODE: &str = "PER12";

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PersonalLoanQuote {
    pub customer_id: Uuid,
    pub amount: Decimal,
    pub term_months: i32,
    pub rate: Decimal,
    pub monthly_amount: Decimal,
    pub tier: ProductTier,
    pub manual_review: bool,
}

/// Quotes, opens and services personal loan contracts.
pub struct PersonalLoanService {
    customers: Arc<dyn CustomerRepository>,
    accounts: Arc<dyn AccountRepository>,
    ledger: Arc<dyn Ledger>,
    store: Arc<dyn ContractRepository>,
    validator: Validator<ProductRequest>,
    notifications: Arc<dyn NotificationSender>,
    clock: Arc<dyn Clock>,
}

impl PersonalLoanService {
    pub fn new(
        customers: Arc<dyn CustomerRepository>,
        accounts: Arc<dyn AccountRepository>,
        ledger: Arc<dyn Ledger>,
        stores: &[Arc<dyn ContractRepository>],
        notifications: Arc<dyn NotificationSender>,
        clock: Arc<dyn Clock>,
    ) -> Self {
        Self {
            customers,
            accounts,
            ledger,
            store: store_of(stores, PRODUCT_CODE),
            validator: personal_loan_validator(),
            notifications,
            clock,
        }
    }

    pub fn quote(&self, request: &ProductRequest) -> Result<PersonalLoanQuote> {
        let errors = self.validator.validate(request);
        if !errors.is_empty() {
            return Err(errors.into());
        }

        let Some(customer) = self.customers.get(request.customer_id) else {
            return Err(Error::not_found("customer").into());
        };

        if !personal_loan::is_eligible(&customer, self.clock.today()) {
            return Err(Error::new(
                "customer.notEligible",
                "The customer may not hold this product.",
            )
            .into());
        }

        let tier = personal_loan::tier_for(&customer, request.amount);
        let manual_review = personal_loan::needs_manual_review(&customer, request.amount);
        let apr = calculator::apr(customer.risk, request.term_months)
            - personal_loan::tier_discount(tier);
        let payment = calculator::monthly_payment(request.amount, request.term_months, apr);
        if !calculator::is_affordable(payment, customer.monthly_income) {
            let message = format!("A payment of {payment} is too high for the income.");
            return Err(Error::new("loan.unaffordable", message).into());
        }

        Ok(PersonalLoanQuote {
            customer_id: customer.id,
            amount: request.amount,
            term_months: request.term_months,
            rate: apr,
            monthly_amount: payment,
            tier,
            manual_review,
        })
    }

    pub fn open(&self, request: &ProductRequest) -> Result<ProductContract> {
        let quote = self.quote(request)?;
        if quote.manual_review {
            return Err(Error::new("review.required", "The request needs a manual review.").into());
        }

        let today = self.clock.today();
        let account = Arc::new(Account::new(
            request.customer_id,
            PRODUCT_CODE,
            request.currency.as_str(),
            today,
        ));
        self.accounts.add(Arc::clone(&account));
        account.change_overdraft(request.amount)?;
        self.post(
            &account,
            request.amount,
            EntryKind::Payment,
            "Loan disbursement",
        )?;
        let contract = ProductContract {
            id: Uuid::new_v4(),
            customer_id: request.customer_id,
            account_id: account.id(),
            product: PRODUCT_CODE.to_string(),
            amount: request.amount,
            term_months: request.term_months,
            rate: quote.rate,
            tier: quote.tier,
            starts_on: today,
        };
        self.store.add(contract.clone());
        self.notifications.send(
            request.customer_id,
            "PER12.opened",
            BTreeMap::from([
                ("amount", text::fixed(request.amount, 2)),
                ("rate", text::percent(quote.rate)),
                ("tier", quote.tier.to_string()),
            ]),
        );
        Ok(contract)
    }

    /// The total amount of the active contracts.
    pub fn portfolio(&self) -> Decimal {
        let today = self.clock.today();
        self.store
            .all()
            .iter()
            .filter(|contract| contract.is_active_on(today))
            .map(|contract| contract.amount)
            .sum()
    }

    /// How many contracts there are per tier.
    pub fn tier_mix(&self) -> BTreeMap<ProductTier, usize> {
        let mut mix = BTreeMap::new();
        for contract in self.store.all() {
            *mix.entry(contract.tier).or_insert(0) += 1;
        }

        mix
    }

    /// Books an amount, a debit up to what is available, and returns what was booked.
    fn post(
        &self,
        account: &Account,
        amount: Decimal,
        kind: EntryKind,
        description: &str,
    ) -> Result<Decimal, DomainError> {
        let is_credit = kind == EntryKind::Deposit
            || kind == EntryKind::Interest
            || kind == EntryKind::TransferIn;
        let booked = if is_credit {
            amount
        } else {
            amount.min(account.available())
        };
        if booked <= Decimal::ZERO {
            return Ok(Decimal::ZERO);
        }

        if is_credit {
            account.credit(booked)?;
        } else {
            account.debit(booked)?;
        }

        let now = self.clock.now();
        self.ledger
            .post(LedgerEntry::new(account, booked, kind, now, description));
        Ok(booked)
    }
}

impl MonthEndParticipant for PersonalLoanService {
    fn product(&self) -> &str {
        PRODUCT_CODE
    }

    fn apply_month_end(&self, month_end: NaiveDate) -> Result<MonthEndResult, DomainError> {
        let mut active = self.store.all();
        active.retain(|contract| contract.is_active_on(month_end));
        active.sort_by_key(|contract| contract.starts_on);
        let mut credited = Decimal::ZERO;
        let mut charged = Decimal::ZERO;
        let mut contracts = 0;
        for contract in active {
            let Some(account) = self.accounts.get(contract.account_id) else {
                continue;
            };

            if account.status() != AccountStatus::Open {
                continue;
            }

            contracts += 1;
            let payment =
                calculator::monthly_payment(contract.amount, contract.term_months, contract.rate);
            let owed = Decimal::ZERO.max(-account.balance());
            let interest = (owed * contract.rate / dec!(12)).round_dp(2);
            credited += self.post(&account, payment, EntryKind::Deposit, "Instalment received")?;
            charged += self.post(&account, interest, EntryKind::Fee, "Loan interest")?;
        }

        Ok(MonthEndResult {
            product: PRODUCT_CODE.to_string(),
            contracts,
            credited,
            charged,
        })
    }
}
