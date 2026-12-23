use std::fmt;
use std::sync::{Mutex, MutexGuard, PoisonError};

use chrono::{DateTime, NaiveDate, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

use super::DomainError;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AccountStatus {
    Open,
    Frozen,
    Closed,
}

impl fmt::Display for AccountStatus {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        fmt::Debug::fmt(self, f)
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum EntryKind {
    Deposit,
    Withdrawal,
    TransferIn,
    TransferOut,
    Interest,
    Fee,
    Payment,
}

/// One booking on an account.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct LedgerEntry {
    pub id: Uuid,
    pub account_id: Uuid,
    pub amount: Decimal,
    pub currency: String,
    pub kind: EntryKind,
    pub booked_at: DateTime<Utc>,
    pub description: String,
}

impl LedgerEntry {
    /// A new booking on the account, in its currency.
    pub fn new(
        account: &Account,
        amount: Decimal,
        kind: EntryKind,
        booked_at: DateTime<Utc>,
        description: impl Into<String>,
    ) -> Self {
        Self {
            id: Uuid::new_v4(),
            account_id: account.id(),
            amount,
            currency: account.currency().to_string(),
            kind,
            booked_at,
            description: description.into(),
        }
    }

    pub fn is_credit(&self) -> bool {
        self.kind == EntryKind::Deposit
            || self.kind == EntryKind::TransferIn
            || self.kind == EntryKind::Interest
    }

    pub fn signed_amount(&self) -> Decimal {
        if self.is_credit() {
            self.amount
        } else {
            -self.amount
        }
    }
}

/// An account, with its balance and status. Its holders share it, so what changes sits behind a lock.
#[derive(Debug)]
pub struct Account {
    id: Uuid,
    customer_id: Uuid,
    product: String,
    currency: String,
    opened_on: NaiveDate,
    state: Mutex<AccountState>,
}

#[derive(Debug)]
struct AccountState {
    balance: Decimal,
    overdraft_limit: Decimal,
    status: AccountStatus,
}

impl AccountState {
    fn available(&self) -> Decimal {
        self.balance + self.overdraft_limit
    }
}

impl Account {
    /// A new, empty account without an overdraft.
    pub fn new(
        customer_id: Uuid,
        product: impl Into<String>,
        currency: impl Into<String>,
        opened_on: NaiveDate,
    ) -> Self {
        Self::with_overdraft(customer_id, product, currency, opened_on, Decimal::ZERO)
    }

    pub fn with_overdraft(
        customer_id: Uuid,
        product: impl Into<String>,
        currency: impl Into<String>,
        opened_on: NaiveDate,
        overdraft_limit: Decimal,
    ) -> Self {
        Self {
            id: Uuid::new_v4(),
            customer_id,
            product: product.into(),
            currency: currency.into(),
            opened_on,
            state: Mutex::new(AccountState {
                balance: Decimal::ZERO,
                overdraft_limit,
                status: AccountStatus::Open,
            }),
        }
    }

    pub fn id(&self) -> Uuid {
        self.id
    }

    pub fn customer_id(&self) -> Uuid {
        self.customer_id
    }

    pub fn product(&self) -> &str {
        &self.product
    }

    pub fn currency(&self) -> &str {
        &self.currency
    }

    pub fn opened_on(&self) -> NaiveDate {
        self.opened_on
    }

    pub fn overdraft_limit(&self) -> Decimal {
        self.state().overdraft_limit
    }

    pub fn balance(&self) -> Decimal {
        self.state().balance
    }

    pub fn status(&self) -> AccountStatus {
        self.state().status
    }

    pub fn available(&self) -> Decimal {
        self.state().available()
    }

    pub fn credit(&self, amount: Decimal) -> Result<(), DomainError> {
        let mut state = self.state();
        self.ensure_open(&state)?;
        if amount <= Decimal::ZERO {
            return Err(DomainError::rule("A credit must be positive."));
        }

        state.balance += amount;
        Ok(())
    }

    pub fn debit(&self, amount: Decimal) -> Result<(), DomainError> {
        let mut state = self.state();
        self.ensure_open(&state)?;
        if amount <= Decimal::ZERO {
            return Err(DomainError::rule("A debit must be positive."));
        }

        if amount > state.available() {
            return Err(DomainError::InsufficientFunds {
                account: self.id,
                requested: amount,
                available: state.available(),
            });
        }

        state.balance -= amount;
        Ok(())
    }

    pub fn freeze(&self) -> Result<(), DomainError> {
        let mut state = self.state();
        if state.status == AccountStatus::Closed {
            return Err(self.not_open(&state));
        }

        state.status = AccountStatus::Frozen;
        Ok(())
    }

    pub fn unfreeze(&self) {
        let mut state = self.state();
        if state.status == AccountStatus::Frozen {
            state.status = AccountStatus::Open;
        }
    }

    pub fn close(&self) -> Result<(), DomainError> {
        let mut state = self.state();
        if state.balance != Decimal::ZERO {
            return Err(DomainError::rule(format!(
                "Account {} still holds {}.",
                self.id, state.balance
            )));
        }

        state.status = AccountStatus::Closed;
        Ok(())
    }

    pub fn change_overdraft(&self, limit: Decimal) -> Result<(), DomainError> {
        if limit < Decimal::ZERO {
            return Err(DomainError::rule("An overdraft limit cannot be negative."));
        }

        let mut state = self.state();
        if state.balance < -limit {
            return Err(DomainError::rule("The balance is below the new limit."));
        }

        state.overdraft_limit = limit;
        Ok(())
    }

    fn ensure_open(&self, state: &AccountState) -> Result<(), DomainError> {
        if state.status != AccountStatus::Open {
            return Err(self.not_open(state));
        }

        Ok(())
    }

    fn not_open(&self, state: &AccountState) -> DomainError {
        DomainError::AccountNotOpen {
            account: self.id,
            status: state.status,
        }
    }

    fn state(&self) -> MutexGuard<'_, AccountState> {
        self.state.lock().unwrap_or_else(PoisonError::into_inner)
    }
}
