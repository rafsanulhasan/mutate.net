use std::collections::BTreeMap;
use std::sync::Arc;

use chrono::NaiveDate;
use rust_decimal::Decimal;
use uuid::Uuid;

use super::{AccountRepository, Ledger};
use crate::domain::{EntryKind, Error, LedgerEntry, Result, dates, text};

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct StatementLine {
    pub date: NaiveDate,
    pub description: String,
    pub amount: Decimal,
    pub balance: Decimal,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Statement {
    pub account_id: Uuid,
    pub year: i32,
    pub month: u32,
    pub opening: Decimal,
    pub closing: Decimal,
    pub credits: Decimal,
    pub debits: Decimal,
    pub lines: Vec<StatementLine>,
    pub by_kind: BTreeMap<EntryKind, Decimal>,
}

/// Builds monthly statements from the ledger.
pub struct StatementService {
    accounts: Arc<dyn AccountRepository>,
    ledger: Arc<dyn Ledger>,
}

impl StatementService {
    pub fn new(accounts: Arc<dyn AccountRepository>, ledger: Arc<dyn Ledger>) -> Self {
        Self { accounts, ledger }
    }

    pub fn build(&self, account_id: Uuid, year: i32, month: u32) -> Result<Statement> {
        if month < 1 || month > 12 {
            return Err(Error::new("month.invalid", "The month must be 1 to 12.").into());
        }

        if self.accounts.get(account_id).is_none() {
            return Err(Error::not_found("account").into());
        }

        let Some(first) = NaiveDate::from_ymd_opt(year, month, 1) else {
            return Err(Error::new("year.invalid", "The year is out of range.").into());
        };

        let entries = self.ledger.for_account(account_id);
        let next = dates::add_months(first, 1);
        let opening: Decimal = entries
            .iter()
            .filter(|entry| date_of(entry) < first)
            .map(LedgerEntry::signed_amount)
            .sum();
        let mut in_month: Vec<&LedgerEntry> = entries
            .iter()
            .filter(|entry| date_of(entry) >= first && date_of(entry) < next)
            .collect();
        in_month.sort_by_key(|entry| entry.booked_at);
        let mut lines = Vec::with_capacity(in_month.len());
        let mut by_kind = BTreeMap::new();
        let mut balance = opening;
        for entry in &in_month {
            balance += entry.signed_amount();
            lines.push(StatementLine {
                date: date_of(entry),
                description: entry.description.clone(),
                amount: entry.signed_amount(),
                balance,
            });
            *by_kind.entry(entry.kind).or_insert(Decimal::ZERO) += entry.amount;
        }

        let credits = in_month
            .iter()
            .filter(|entry| entry.is_credit())
            .map(|entry| entry.amount)
            .sum();
        let debits = in_month
            .iter()
            .filter(|entry| !entry.is_credit())
            .map(|entry| entry.amount)
            .sum();
        Ok(Statement {
            account_id,
            year,
            month,
            opening,
            closing: balance,
            credits,
            debits,
            lines,
            by_kind,
        })
    }
}

/// The statement as plain text.
pub fn render(statement: &Statement) -> String {
    let mut text = format!("Statement {}-{:02}\n", statement.year, statement.month);
    text.push_str(&format!(
        "Opening balance {}\n",
        text::grouped(statement.opening, 2)
    ));
    for line in &statement.lines {
        text.push_str(&format!(
            "{} {:<30} {:>12} {:>12}\n",
            line.date,
            line.description,
            text::grouped(line.amount, 2),
            text::grouped(line.balance, 2)
        ));
    }

    text.push_str(&format!(
        "Closing balance {}\n",
        text::grouped(statement.closing, 2)
    ));
    text
}

fn date_of(entry: &LedgerEntry) -> NaiveDate {
    entry.booked_at.date_naive()
}
