use bank::application::{MonthEndParticipant, ProductRequest, store_of};
use bank::domain::ProductTier;
use chrono::NaiveDate;
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use crate::assert_in_range;
use crate::fixture::{BankFixture, CustomerSpec, TODAY};

fn request(customer_id: Uuid, amount: Decimal) -> ProductRequest {
    ProductRequest::new(customer_id, amount, 36, "EUR")
}

#[test]
fn quote_for_an_eligible_customer_succeeds() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec::default());
    let quote = fixture
        .bank
        .personal_loan
        .quote(&request(customer.id, dec!(2000)))
        .unwrap();
    assert_eq!(dec!(2000), quote.amount);
    assert_eq!(ProductTier::Bronze, quote.tier);
    assert!(!quote.manual_review);
    assert_eq!(dec!(0.0690), quote.rate);
    assert_in_range(quote.monthly_amount, dec!(61.64), dec!(61.68));
}

#[test]
fn quote_for_an_unknown_customer_fails() {
    let fixture = BankFixture::new();
    let request = request(Uuid::new_v4(), dec!(2000));
    let errors = fixture.bank.personal_loan.quote(&request).unwrap_err();
    assert!(errors.has("customer.notFound"));
}

#[test]
fn quote_for_a_customer_outside_the_markets_is_refused() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec {
        country: "PT",
        ..CustomerSpec::default()
    });
    let request = request(customer.id, dec!(2000));
    let errors = fixture.bank.personal_loan.quote(&request).unwrap_err();
    assert!(errors.has("customer.notEligible"));
}

#[test]
fn an_invalid_request_is_refused() {
    let fixture = BankFixture::new();
    let request = request(Uuid::new_v4(), Decimal::ZERO);
    let errors = fixture.bank.personal_loan.quote(&request).unwrap_err();
    assert!(errors.has("amount.positive"));
    assert!(!errors.has("customer.notFound"));
}

#[test]
fn open_books_the_contract_and_notifies() {
    let fixture = BankFixture::new();
    let customer = fixture.new_customer(CustomerSpec::default());
    let contract = fixture
        .bank
        .personal_loan
        .open(&request(customer.id, dec!(2000)))
        .unwrap();
    assert_eq!("PER12", contract.product);
    assert_eq!(TODAY, contract.starts_on);
    let account = fixture.bank.accounts.get(contract.account_id).unwrap();
    assert_eq!(dec!(-2000), account.balance());
    assert!(fixture.was_notified(customer.id, "PER12.opened"));
    let held = store_of(&fixture.bank.contracts, "PER12").by_customer(customer.id);
    assert_eq!(1, held.len());
}

#[test]
fn month_end_books_interest_and_fees_for_open_contracts() {
    let fixture = BankFixture::slow();
    let customer = fixture.new_customer(CustomerSpec::default());
    let service = &fixture.bank.personal_loan;
    service.open(&request(customer.id, dec!(2000))).unwrap();
    let month_end = NaiveDate::from_ymd_opt(2026, 6, 30).unwrap();
    let result = service.apply_month_end(month_end).unwrap();
    assert_eq!(1, result.contracts);
    assert_in_range(result.credited, dec!(61.64), dec!(61.68));
    assert!(result.charged > Decimal::ZERO);
}
