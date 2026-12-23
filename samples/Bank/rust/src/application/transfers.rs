use std::cmp::Reverse;
use std::sync::Arc;

use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::{AccountRepository, Clock, CustomerRepository, ExchangeRates, Ledger};
use crate::domain::{
    Account, AccountStatus, EntryKind, Error, LedgerEntry, Result, RiskRating, currencies,
};

pub const INSTANT_FEE: Decimal = dec!(0.50);
pub const FOREIGN_FEE_RATE: Decimal = dec!(0.0025);
pub const MINIMUM_FOREIGN_FEE: Decimal = dec!(2.00);
pub const LARGE_TRANSFER: Decimal = dec!(15_000);

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TransferRequest {
    pub from: Uuid,
    pub to: Uuid,
    pub amount: Decimal,
    pub reference: String,
    pub instant: bool,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TransferReceipt {
    pub id: Uuid,
    pub debited: Decimal,
    pub credited: Decimal,
    pub fee: Decimal,
    pub rate: Decimal,
}

/// Moves money between accounts, across currencies, with fees and limits.
pub struct TransferService {
    accounts: Arc<dyn AccountRepository>,
    customers: Arc<dyn CustomerRepository>,
    ledger: Arc<dyn Ledger>,
    rates: Arc<dyn ExchangeRates>,
    clock: Arc<dyn Clock>,
}

impl TransferService {
    pub fn new(
        accounts: Arc<dyn AccountRepository>,
        customers: Arc<dyn CustomerRepository>,
        ledger: Arc<dyn Ledger>,
        rates: Arc<dyn ExchangeRates>,
        clock: Arc<dyn Clock>,
    ) -> Self {
        Self {
            accounts,
            customers,
            ledger,
            rates,
            clock,
        }
    }

    pub fn transfer(&self, request: &TransferRequest) -> Result<TransferReceipt> {
        if request.amount <= Decimal::ZERO {
            return Err(Error::new("amount.positive", "The amount must be positive.").into());
        }

        if request.from == request.to {
            return Err(Error::new("transfer.sameAccount", "Pick two different accounts.").into());
        }

        if request.reference.trim().is_empty() || request.reference.chars().count() > 140 {
            return Err(Error::new(
                "reference.invalid",
                "A reference of 1 to 140 characters is required.",
            )
            .into());
        }

        let from = self.accounts.get(request.from);
        let to = self.accounts.get(request.to);
        let (Some(from), Some(to)) = (from, to) else {
            return Err(Error::not_found("account").into());
        };

        if from.status() != AccountStatus::Open || to.status() != AccountStatus::Open {
            return Err(Error::new("account.notOpen", "Both accounts must be open.").into());
        }

        let Some(owner) = self.customers.get(from.customer_id()) else {
            return Err(Error::not_found("customer").into());
        };

        if request.amount >= LARGE_TRANSFER && owner.risk >= RiskRating::High {
            return Err(Error::new(
                "transfer.review",
                "Large transfers of high-risk customers need a review.",
            )
            .into());
        }

        let mut rate = Decimal::ONE;
        let mut fee = if request.instant {
            INSTANT_FEE
        } else {
            Decimal::ZERO
        };
        if from.currency() != to.currency() {
            let Some(quoted) = self.rates.rate(from.currency(), to.currency()) else {
                let message = format!("No rate for {}/{}.", from.currency(), to.currency());
                return Err(Error::new("fx.unavailable", message).into());
            };

            rate = quoted;
            fee += MINIMUM_FOREIGN_FEE.max((request.amount * FOREIGN_FEE_RATE).round_dp(2));
        }

        let debit = request.amount + fee;
        if debit > from.available() {
            let message = format!("Only {} is available.", from.available());
            return Err(Error::new("funds.insufficient", message).into());
        }

        let credit = (request.amount * rate).round_dp(currencies::decimal_places(to.currency()));
        if credit <= Decimal::ZERO {
            let message = format!("The amount is nothing in {}.", to.currency());
            return Err(Error::new("amount.tooSmall", message).into());
        }

        from.debit(debit)?;
        to.credit(credit)?;
        let reference = &request.reference;
        self.post(&from, request.amount, EntryKind::TransferOut, reference);
        if fee > Decimal::ZERO {
            self.post(&from, fee, EntryKind::Fee, "Transfer fee");
        }

        self.post(&to, credit, EntryKind::TransferIn, reference);
        Ok(TransferReceipt {
            id: Uuid::new_v4(),
            debited: debit,
            credited: credit,
            fee,
            rate,
        })
    }

    /// Runs the transfers one by one: instant ones first, then from small to large.
    pub fn batch(&self, mut requests: Vec<TransferRequest>) -> Vec<Result<TransferReceipt>> {
        requests.sort_by_key(|request| (Reverse(request.instant), request.amount));
        let mut results = Vec::new();
        for request in &requests {
            results.push(self.transfer(request));
        }

        results
    }

    fn post(&self, account: &Account, amount: Decimal, kind: EntryKind, description: &str) {
        let now = self.clock.now();
        self.ledger
            .post(LedgerEntry::new(account, amount, kind, now, description));
    }
}
