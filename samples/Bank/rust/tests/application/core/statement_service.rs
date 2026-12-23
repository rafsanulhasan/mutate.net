use bank::application::statements::render;
use bank::domain::dates::add_months;
use bank::domain::{EntryKind, LedgerEntry};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use crate::fixture::{BankFixture, CustomerSpec, NOW, TODAY};

#[test]
fn a_statement_totals_the_month() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec::default());
    let accounts = &fixture.bank.account_service;
    let account = accounts
        .open(customer.id, "CUR", "EUR", Decimal::ZERO)
        .unwrap();
    accounts.deposit(account.id(), dec!(500), "salary").unwrap();
    accounts
        .withdraw(account.id(), dec!(120), "groceries")
        .unwrap();
    accounts.deposit(account.id(), dec!(20), "refund").unwrap();
    let last_month = add_months(TODAY, -1).and_time(NOW.time()).and_utc();
    fixture.bank.ledger.post(LedgerEntry::new(
        &account,
        dec!(100),
        EntryKind::Deposit,
        last_month,
        "earlier",
    ));

    let statement = fixture.bank.statements.build(account.id(), 2026, 6);
    let statement = statement.unwrap();
    assert_eq!(dec!(100), statement.opening);
    assert_eq!(dec!(500), statement.closing);
    assert_eq!(dec!(520), statement.credits);
    assert_eq!(dec!(120), statement.debits);
    assert_eq!(3, statement.lines.len());
    assert_eq!(dec!(520), statement.by_kind[&EntryKind::Deposit]);
    let text = render(&statement);
    assert!(text.contains("Statement 2026-06"), "{text}");
    assert!(text.contains("Closing balance 500.00"), "{text}");
}

#[test]
fn the_month_must_exist() {
    let fixture = BankFixture::new();
    for month in [0, 13] {
        let statement = fixture.bank.statements.build(Uuid::new_v4(), 2026, month);
        assert!(statement.unwrap_err().has("month.invalid"), "{month}");
    }
}

#[test]
fn unknown_accounts_have_no_statement() {
    let fixture = BankFixture::new();
    let statement = fixture.bank.statements.build(Uuid::new_v4(), 2026, 6);
    assert!(statement.unwrap_err().has("account.notFound"));
}
