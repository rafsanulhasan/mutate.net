use bank::domain::{Account, AccountStatus, DomainError, EntryKind, LedgerEntry};
use chrono::DateTime;
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use crate::date;

fn new_account(overdraft: Decimal) -> Account {
    Account::with_overdraft(Uuid::new_v4(), "CUR", "EUR", date(2026, 1, 1), overdraft)
}

#[track_caller]
fn assert_rule(result: Result<(), DomainError>) {
    assert!(matches!(result, Err(DomainError::Rule(_))), "{result:?}");
}

#[track_caller]
fn assert_not_open(result: Result<(), DomainError>) {
    assert!(
        matches!(result, Err(DomainError::AccountNotOpen { .. })),
        "{result:?}"
    );
}

#[test]
fn credit_and_debit() {
    let account = new_account(dec!(100));
    account.credit(dec!(50)).unwrap();
    account.debit(dec!(120)).unwrap();
    assert_eq!(dec!(-70), account.balance());
    assert_eq!(dec!(30), account.available());
    let expected = DomainError::InsufficientFunds {
        account: account.id(),
        requested: dec!(30.01),
        available: dec!(30),
    };
    assert_eq!(Err(expected), account.debit(dec!(30.01)));
}

#[test]
fn amounts_must_be_positive() {
    for amount in [dec!(0), dec!(-1)] {
        let account = new_account(Decimal::ZERO);
        assert_rule(account.credit(amount));
        assert_rule(account.debit(amount));
    }
}

#[test]
fn frozen_and_closed_accounts() {
    let account = new_account(Decimal::ZERO);
    account.freeze().unwrap();
    assert_not_open(account.credit(dec!(1)));
    account.unfreeze();
    account.credit(dec!(1)).unwrap();
    assert_rule(account.close());
    account.debit(dec!(1)).unwrap();
    account.close().unwrap();
    assert_eq!(AccountStatus::Closed, account.status());
    assert_not_open(account.freeze());
}

#[test]
fn overdraft_changes() {
    let account = new_account(dec!(100));
    account.debit(dec!(80)).unwrap();
    assert_rule(account.change_overdraft(dec!(50)));
    assert_rule(account.change_overdraft(dec!(-1)));
    account.change_overdraft(dec!(80)).unwrap();
    assert_eq!(Decimal::ZERO, account.available());
}

#[test]
fn ledger_entries_know_their_sign() {
    let account = new_account(Decimal::ZERO);
    let credit = LedgerEntry::new(
        &account,
        dec!(5),
        EntryKind::Interest,
        DateTime::UNIX_EPOCH,
        "i",
    );
    let debit = LedgerEntry {
        kind: EntryKind::Fee,
        ..credit.clone()
    };
    assert_eq!(dec!(5), credit.signed_amount());
    assert_eq!(dec!(-5), debit.signed_amount());
}
