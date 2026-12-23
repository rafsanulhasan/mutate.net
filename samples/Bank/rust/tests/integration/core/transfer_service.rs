use std::sync::Arc;

use bank::application::transfers::TransferRequest;
use bank::domain::Account;
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use crate::fixture::{BankFixture, CustomerSpec};

/// Two accounts of one new customer, the first one funded.
fn accounts_of(
    fixture: &BankFixture,
    customer: CustomerSpec,
    currencies: [&str; 2],
    balance: Decimal,
) -> [Arc<Account>; 2] {
    let customer = fixture.new_customer(customer);
    let service = &fixture.bank.account_service;
    let accounts = currencies.map(|currency| {
        service
            .open(customer.id, "CUR", currency, Decimal::ZERO)
            .unwrap()
    });
    if balance > Decimal::ZERO {
        service
            .deposit(accounts[0].id(), balance, "funding")
            .unwrap();
    }

    accounts
}

fn euro_accounts(fixture: &BankFixture, balance: Decimal) -> [Arc<Account>; 2] {
    accounts_of(fixture, CustomerSpec::default(), ["EUR", "EUR"], balance)
}

fn request(from: &Account, to: Uuid, amount: Decimal, reference: &str) -> TransferRequest {
    TransferRequest {
        from: from.id(),
        to,
        amount,
        reference: reference.to_string(),
        instant: false,
    }
}

fn instant(request: TransferRequest) -> TransferRequest {
    TransferRequest {
        instant: true,
        ..request
    }
}

#[test]
fn a_transfer_moves_the_amount() {
    let fixture = BankFixture::new();
    let [from, to] = euro_accounts(&fixture, dec!(1000));
    let request = request(&from, to.id(), dec!(300), "rent");
    let receipt = fixture.bank.transfers.transfer(&request).unwrap();
    assert_eq!(dec!(700), from.balance());
    assert_eq!(dec!(300), to.balance());
    assert_eq!(Decimal::ZERO, receipt.fee);
    assert_eq!(Decimal::ONE, receipt.rate);
}

#[test]
fn instant_transfers_cost_a_fee() {
    let fixture = BankFixture::new();
    let [from, to] = euro_accounts(&fixture, dec!(1000));
    let request = instant(request(&from, to.id(), dec!(100), "now"));
    let receipt = fixture.bank.transfers.transfer(&request).unwrap();
    assert_eq!(dec!(0.50), receipt.fee);
    assert_eq!(dec!(899.50), from.balance());
}

#[test]
fn cross_currency_transfers_convert_and_charge() {
    let fixture = BankFixture::new();
    for (currencies, amount, credited, fee) in [
        (["EUR", "USD"], dec!(1000), dec!(1086.96), dec!(2.50)),
        (["GBP", "EUR"], dec!(200), dec!(234.00), dec!(2.00)),
        (["EUR", "JPY"], dec!(100), dec!(16393), dec!(2.00)),
    ] {
        let customer = CustomerSpec::default();
        let [from, to] = accounts_of(&fixture, customer, currencies, dec!(5000));
        let request = request(&from, to.id(), amount, "fx");
        let receipt = fixture.bank.transfers.transfer(&request).unwrap();
        assert_eq!(credited, to.balance(), "{currencies:?}");
        assert_eq!(fee, receipt.fee, "{currencies:?}");
    }
}

#[test]
fn a_reference_is_required() {
    let fixture = BankFixture::new();
    for reference in ["", "   "] {
        let [from, to] = euro_accounts(&fixture, Decimal::ZERO);
        let request = request(&from, to.id(), dec!(1), reference);
        let refused = fixture.bank.transfers.transfer(&request);
        assert!(refused.unwrap_err().has("reference.invalid"));
    }
}

#[test]
fn same_account_unknown_account_and_insufficient_funds_are_refused() {
    let fixture = BankFixture::new();
    let [from, to] = euro_accounts(&fixture, dec!(50));
    for (to, amount, code) in [
        (from.id(), dec!(1), "transfer.sameAccount"),
        (Uuid::new_v4(), dec!(1), "account.notFound"),
        (to.id(), dec!(50.01), "funds.insufficient"),
        (to.id(), dec!(0), "amount.positive"),
    ] {
        let request = request(&from, to, amount, "x");
        let refused = fixture.bank.transfers.transfer(&request);
        assert!(refused.unwrap_err().has(code), "{code}");
    }
}

#[test]
fn an_amount_that_converts_to_nothing_is_refused() {
    let fixture = BankFixture::new();
    let customer = CustomerSpec::default();
    let [from, to] = accounts_of(&fixture, customer, ["JPY", "EUR"], dec!(100));
    let refused = fixture
        .bank
        .transfers
        .transfer(&request(&from, to.id(), dec!(0.50), "fx"));
    assert!(refused.unwrap_err().has("amount.tooSmall"));
    assert_eq!(dec!(100), from.balance());
}

#[test]
fn large_transfers_of_high_risk_customers_need_review() {
    let fixture = BankFixture::new();
    let customer = CustomerSpec {
        country: "PT",
        income: Decimal::ZERO,
        ..CustomerSpec::default()
    };
    let [from, to] = accounts_of(&fixture, customer, ["EUR", "EUR"], dec!(20_000));
    let transfers = &fixture.bank.transfers;
    let refused = transfers.transfer(&request(&from, to.id(), dec!(15_000), "big"));
    assert!(refused.unwrap_err().has("transfer.review"));
    let accepted = transfers.transfer(&request(&from, to.id(), dec!(14_999), "big"));
    assert!(accepted.is_ok());
}

#[test]
fn a_batch_runs_instant_transfers_first_and_smallest_first() {
    let fixture = BankFixture::new();
    let [from, to] = euro_accounts(&fixture, dec!(100));
    let results = fixture.bank.transfers.batch(vec![
        request(&from, to.id(), dec!(60), "a"),
        instant(request(&from, to.id(), dec!(30), "b")),
        request(&from, to.id(), dec!(50), "c"),
    ]);
    let succeeded: Vec<bool> = results.iter().map(|result| result.is_ok()).collect();
    assert_eq!([true, true, false], *succeeded);
    assert_eq!(dec!(19.50), from.balance());
}
