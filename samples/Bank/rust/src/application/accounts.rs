use std::cmp::Reverse;
use std::sync::Arc;

use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::{AccountRepository, Clock, CustomerRepository, Ledger};
use crate::domain::{
    Account, AccountStatus, EntryKind, Error, LedgerEntry, Result, RiskRating, currencies,
};

pub const DAILY_WITHDRAWAL_LIMIT: Decimal = dec!(5000);

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct AccountSummary {
    pub id: Uuid,
    pub product: String,
    pub currency: String,
    pub balance: Decimal,
    pub available: Decimal,
    pub status: AccountStatus,
}

/// Opens accounts and books deposits and withdrawals.
pub struct AccountService {
    customers: Arc<dyn CustomerRepository>,
    accounts: Arc<dyn AccountRepository>,
    ledger: Arc<dyn Ledger>,
    clock: Arc<dyn Clock>,
}

impl AccountService {
    pub fn new(
        customers: Arc<dyn CustomerRepository>,
        accounts: Arc<dyn AccountRepository>,
        ledger: Arc<dyn Ledger>,
        clock: Arc<dyn Clock>,
    ) -> Self {
        Self {
            customers,
            accounts,
            ledger,
            clock,
        }
    }

    pub fn open(
        &self,
        customer_id: Uuid,
        product: &str,
        currency: &str,
        overdraft: Decimal,
    ) -> Result<Arc<Account>> {
        let Some(customer) = self.customers.get(customer_id) else {
            return Err(Error::not_found("customer").into());
        };

        if !currencies::is_supported(currency) {
            let message = format!("{currency} is not supported.");
            return Err(Error::new("currency.unsupported", message).into());
        }

        let today = self.clock.today();
        if overdraft > Decimal::ZERO
            && (customer.risk >= RiskRating::High || !customer.is_adult_on(today))
        {
            return Err(
                Error::new("overdraft.notAllowed", "No overdraft for this customer.").into(),
            );
        }

        let existing = self.accounts.by_customer(customer_id);
        let open = existing
            .iter()
            .filter(|account| account.status() != AccountStatus::Closed)
            .count();
        if open >= 10 {
            return Err(Error::new(
                "account.tooMany",
                "A customer may hold at most 10 open accounts.",
            )
            .into());
        }

        let account = Arc::new(Account::with_overdraft(
            customer_id,
            product,
            currency,
            today,
            overdraft,
        ));
        self.accounts.add(Arc::clone(&account));
        Ok(account)
    }

    /// Books a deposit and returns the new balance.
    pub fn deposit(&self, account_id: Uuid, amount: Decimal, description: &str) -> Result<Decimal> {
        if amount <= Decimal::ZERO {
            return Err(Error::new("amount.positive", "The amount must be positive.").into());
        }

        let Some(account) = self.accounts.get(account_id) else {
            return Err(Error::not_found("account").into());
        };

        if account.status() != AccountStatus::Open {
            let message = format!("The account is {}.", account.status());
            return Err(Error::new("account.notOpen", message).into());
        }

        account.credit(amount)?;
        self.post(&account, amount, EntryKind::Deposit, description);
        Ok(account.balance())
    }

    /// Books a withdrawal and returns the new balance.
    pub fn withdraw(
        &self,
        account_id: Uuid,
        amount: Decimal,
        description: &str,
    ) -> Result<Decimal> {
        if amount <= Decimal::ZERO {
            return Err(Error::new("amount.positive", "The amount must be positive.").into());
        }

        let Some(account) = self.accounts.get(account_id) else {
            return Err(Error::not_found("account").into());
        };

        if account.status() != AccountStatus::Open {
            let message = format!("The account is {}.", account.status());
            return Err(Error::new("account.notOpen", message).into());
        }

        let today = self.clock.today();
        let withdrawn: Decimal = self
            .ledger
            .for_account(account_id)
            .iter()
            .filter(|entry| {
                entry.kind == EntryKind::Withdrawal && entry.booked_at.date_naive() == today
            })
            .map(|entry| entry.amount)
            .sum();
        if withdrawn + amount > DAILY_WITHDRAWAL_LIMIT {
            let message = format!("The daily limit of {DAILY_WITHDRAWAL_LIMIT} would be exceeded.");
            return Err(Error::new("limit.daily", message).into());
        }

        if amount > account.available() {
            let message = format!("Only {} is available.", account.available());
            return Err(Error::new("funds.insufficient", message).into());
        }

        account.debit(amount)?;
        self.post(&account, amount, EntryKind::Withdrawal, description);
        Ok(account.balance())
    }

    /// The accounts of a customer that are not closed, by product and then from high to low balance.
    pub fn summaries(&self, customer_id: Uuid) -> Vec<AccountSummary> {
        let mut summaries: Vec<AccountSummary> = self
            .accounts
            .by_customer(customer_id)
            .iter()
            .filter(|account| account.status() != AccountStatus::Closed)
            .map(|account| AccountSummary {
                id: account.id(),
                product: account.product().to_string(),
                currency: account.currency().to_string(),
                balance: account.balance(),
                available: account.available(),
                status: account.status(),
            })
            .collect();
        summaries.sort_by_key(|summary| (summary.product.clone(), Reverse(summary.balance)));
        summaries
    }

    pub fn close(&self, account_id: Uuid) -> Result<()> {
        let Some(account) = self.accounts.get(account_id) else {
            return Err(Error::not_found("account").into());
        };

        if account.balance() != Decimal::ZERO {
            return Err(
                Error::new("account.notEmpty", "Empty the account before closing it.").into(),
            );
        }

        account.close()?;
        Ok(())
    }

    fn post(&self, account: &Account, amount: Decimal, kind: EntryKind, description: &str) {
        let now = self.clock.now();
        self.ledger
            .post(LedgerEntry::new(account, amount, kind, now, description));
    }
}
