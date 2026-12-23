use std::sync::Arc;

use bank::domain::{Account, AccountStatus, RiskRating, Segment};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use crate::fixture::{BankFixture, CustomerSpec};

fn open(fixture: &BankFixture, deposit: Decimal, overdraft: Decimal) -> Arc<Account> {
    let customer = fixture.new_customer(CustomerSpec::default());
    let service = &fixture.bank.account_service;
    let account = service.open(customer.id, "CUR", "EUR", overdraft).unwrap();
    if deposit > Decimal::ZERO {
        service.deposit(account.id(), deposit, "salary").unwrap();
    }

    account
}

#[test]
fn open_refuses_unknown_customers_and_currencies() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec::default());
    let service = &fixture.bank.account_service;
    let unknown = service.open(Uuid::new_v4(), "CUR", "EUR", Decimal::ZERO);
    assert!(unknown.unwrap_err().has("customer.notFound"));
    let unsupported = service.open(customer.id, "CUR", "XYZ", Decimal::ZERO);
    assert!(unsupported.unwrap_err().has("currency.unsupported"));
}

#[test]
fn high_risk_customers_get_no_overdraft() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec {
        country: "PT",
        segment: Segment::Business,
        income: Decimal::ZERO,
        ..CustomerSpec::default()
    });
    assert_eq!(RiskRating::High, customer.risk);
    let service = &fixture.bank.account_service;
    let refused = service.open(customer.id, "CUR", "EUR", dec!(500));
    assert!(refused.unwrap_err().has("overdraft.notAllowed"));
}

#[test]
fn a_customer_holds_at_most_ten_open_accounts() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec::default());
    let service = &fixture.bank.account_service;
    for _ in 0..10 {
        let opened = service.open(customer.id, "CUR", "EUR", Decimal::ZERO);
        assert!(opened.is_ok());
    }

    let refused = service.open(customer.id, "CUR", "EUR", Decimal::ZERO);
    assert!(refused.unwrap_err().has("account.tooMany"));
}

#[test]
fn deposit_and_withdraw_move_the_balance() {
    let fixture = BankFixture::new();
    let account = open(&fixture, dec!(1000), Decimal::ZERO);
    let service = &fixture.bank.account_service;
    let after = service.withdraw(account.id(), dec!(250), "rent");
    assert_eq!(Ok(dec!(750)), after);
    assert_eq!(dec!(750), account.balance());
}

#[test]
fn amounts_must_be_positive() {
    let fixture = BankFixture::new();
    let service = &fixture.bank.account_service;
    for amount in [dec!(0), dec!(-5)] {
        let account = open(&fixture, Decimal::ZERO, Decimal::ZERO);
        let deposit = service.deposit(account.id(), amount, "x");
        assert!(deposit.unwrap_err().has("amount.positive"));
        let withdrawal = service.withdraw(account.id(), amount, "x");
        assert!(withdrawal.unwrap_err().has("amount.positive"));
    }
}

#[test]
fn withdrawals_respect_the_daily_limit() {
    let fixture = BankFixture::new();
    let account = open(&fixture, dec!(9000), Decimal::ZERO);
    let service = &fixture.bank.account_service;
    assert!(service.withdraw(account.id(), dec!(3000), "a").is_ok());
    assert!(service.withdraw(account.id(), dec!(2000), "b").is_ok());
    let refused = service.withdraw(account.id(), dec!(0.01), "c");
    assert!(refused.unwrap_err().has("limit.daily"));
}

#[test]
fn withdrawals_cannot_exceed_balance_and_overdraft() {
    let fixture = BankFixture::new();
    let account = open(&fixture, dec!(100), dec!(50));
    let service = &fixture.bank.account_service;
    let refused = service.withdraw(account.id(), dec!(150.01), "x");
    assert!(refused.unwrap_err().has("funds.insufficient"));
    let after = service.withdraw(account.id(), dec!(150), "x");
    assert_eq!(Ok(dec!(-50)), after);
}

#[test]
fn frozen_accounts_take_no_bookings() {
    let fixture = BankFixture::new();
    let account = open(&fixture, dec!(100), Decimal::ZERO);
    let service = &fixture.bank.account_service;
    account.freeze().unwrap();
    let deposit = service.deposit(account.id(), dec!(1), "x");
    assert!(deposit.unwrap_err().has("account.notOpen"));
    let withdrawal = service.withdraw(account.id(), dec!(1), "x");
    assert!(withdrawal.unwrap_err().has("account.notOpen"));
    account.unfreeze();
    assert!(service.deposit(account.id(), dec!(1), "x").is_ok());
}

#[test]
fn only_empty_accounts_close() {
    let fixture = BankFixture::new();
    let account = open(&fixture, dec!(10), Decimal::ZERO);
    let service = &fixture.bank.account_service;
    let refused = service.close(account.id());
    assert!(refused.unwrap_err().has("account.notEmpty"));
    service.withdraw(account.id(), dec!(10), "x").unwrap();
    assert!(service.close(account.id()).is_ok());
    assert_eq!(AccountStatus::Closed, account.status());
    let unknown = service.close(Uuid::new_v4());
    assert!(unknown.unwrap_err().has("account.notFound"));
}

#[test]
fn summaries_list_open_accounts_by_product_then_balance() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec::default());
    let service = &fixture.bank.account_service;
    let [a, b, c] = ["SAV", "CUR", "CUR"].map(|product| {
        let opened = service.open(customer.id, product, "EUR", Decimal::ZERO);
        opened.unwrap().id()
    });
    service.deposit(c, dec!(50), "x").unwrap();
    service.close(a).unwrap();
    let summaries = service.summaries(customer.id);
    let ids: Vec<Uuid> = summaries.iter().map(|summary| summary.id).collect();
    assert_eq!([c, b], *ids);
}
