use bank::application::ProductRequest;
use bank::application::term_deposit::validator::term_deposit_validator;
use rust_decimal::dec;
use uuid::Uuid;

use crate::codes;

#[test]
fn a_complete_request_is_valid() {
    let request = ProductRequest::new(Uuid::new_v4(), dec!(2000), 12, "EUR");
    assert!(term_deposit_validator().validate(&request).is_empty());
}

#[test]
fn a_broken_rule_is_reported_by_code() {
    for (amount, term, currency, code) in [
        (dec!(0), 12, "EUR", "amount.positive"),
        (dec!(2_000_001), 12, "EUR", "amount.max"),
        (dec!(100), 121, "EUR", "term.range"),
        (dec!(100), 12, "XYZ", "currency.unsupported"),
    ] {
        let request = ProductRequest::new(Uuid::new_v4(), amount, term, currency);
        let errors = term_deposit_validator().validate(&request);
        assert_eq!([code], *codes(&errors));
    }
}

#[test]
fn missing_customer_and_long_purpose_are_both_reported() {
    let request = ProductRequest {
        purpose: Some("x".repeat(201)),
        ..ProductRequest::new(Uuid::nil(), dec!(2000), 12, "EUR")
    };
    let errors = term_deposit_validator().validate(&request);
    assert_eq!(["customer.required", "purpose.length"], *codes(&errors));
}
