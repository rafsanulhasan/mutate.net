use std::collections::BTreeMap;
use std::sync::Arc;

use chrono::{Datelike, NaiveDate};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::calculator;
use super::validator::term_deposit_validator;
use crate::application::{
    AccountRepository, Clock, ContractRepository, CustomerRepository, Ledger, MonthEndParticipant,
    MonthEndResult, NotificationSender, ProductContract, ProductRequest, Validator, store_of,
};
use crate::domain::products::term_deposit;
use crate::domain::{
    Account, AccountStatus, DomainError, EntryKind, Error, LedgerEntry, ProductTier, Result, text,
};

pub const PRODUCT_CODE: &str = "TER11";

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TermDepositQuote {
    pub customer_id: Uuid,
    pub amount: Decimal,
    pub term_months: i32,
    pub rate: Decimal,
    pub monthly_amount: Decimal,
    pub tier: ProductTier,
    pub manual_review: bool,
}

/// Quotes, opens and services term deposit contracts.
pub struct TermDepositService {
    customers: Arc<dyn CustomerRepository>,
    accounts: Arc<dyn AccountRepository>,
    ledger: Arc<dyn Ledger>,
    store: Arc<dyn ContractRepository>,
    validator: Validator<ProductRequest>,
    notifications: Arc<dyn NotificationSender>,
    clock: Arc<dyn Clock>,
}

impl TermDepositService {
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
            validator: term_deposit_validator(),
            notifications,
            clock,
        }
    }

    pub fn quote(&self, request: &ProductRequest) -> Result<TermDepositQuote> {
        let errors = self.validator.validate(request);
        if !errors.is_empty() {
            return Err(errors.into());
        }

        let Some(customer) = self.customers.get(request.customer_id) else {
            return Err(Error::not_found("customer").into());
        };

        if !term_deposit::is_eligible(&customer, self.clock.today()) {
            return Err(Error::new(
                "customer.notEligible",
                "The customer may not hold this product.",
            )
            .into());
        }

        let tier = term_deposit::tier_for(&customer, request.amount);
        let manual_review = term_deposit::needs_manual_review(&customer, request.amount);
        let rate = calculator::annual_rate(request.amount, request.term_months)
            + term_deposit::tier_discount(tier) / dec!(4);
        let monthly_amount = calculator::monthly_interest(request.amount, request.term_months);
        Ok(TermDepositQuote {
            customer_id: customer.id,
            amount: request.amount,
            term_months: request.term_months,
            rate,
            monthly_amount,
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
        self.post(
            &account,
            request.amount,
            EntryKind::Deposit,
            "Opening deposit",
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
            "TER11.opened",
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

impl MonthEndParticipant for TermDepositService {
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
            let tenure = (month_end.year() - contract.starts_on.year()) * 12
                + month_end.month() as i32
                - contract.starts_on.month() as i32;
            let interest = calculator::monthly_interest(account.balance(), tenure);
            let transactions = self
                .ledger
                .for_account(account.id())
                .iter()
                .filter(|entry| {
                    entry.kind == EntryKind::Withdrawal
                        || entry.kind == EntryKind::TransferOut
                        || entry.kind == EntryKind::Payment
                })
                .count();
            let fee = calculator::fee(account.balance(), transactions as i32);
            credited += self.post(&account, interest, EntryKind::Interest, "Monthly interest")?;
            charged += self.post(&account, fee, EntryKind::Fee, "Monthly fee")?;
        }

        Ok(MonthEndResult {
            product: PRODUCT_CODE.to_string(),
            contracts,
            credited,
            charged,
        })
    }
}
