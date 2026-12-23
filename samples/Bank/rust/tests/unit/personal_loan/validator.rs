use bank::application::ProductRequest;
use bank::application::personal_loan::validator::personal_loan_validator;
use rust_decimal::dec;
use uuid::Uuid;

use crate::codes;

#[test]
fn a_complete_request_is_valid() {
    let request = ProductRequest::new(Uuid::new_v4(), dec!(2000), 36, "EUR");
    assert!(personal_loan_validator().validate(&request).is_empty());
}

#[test]
fn a_broken_rule_is_reported_by_code() {
    for (amount, term, currency, code) in [
        (dec!(0), 36, "EUR", "amount.positive"),
        (dec!(75_001), 36, "EUR", "amount.max"),
        (dec!(100), 97, "EUR", "term.range"),
        (dec!(100), 36, "XYZ", "currency.unsupported"),
    ] {
        let request = ProductRequest::new(Uuid::new_v4(), amount, term, currency);
        let errors = personal_loan_validator().validate(&request);
        assert_eq!([code], *codes(&errors));
    }
}

#[test]
fn missing_customer_and_long_purpose_are_both_reported() {
    let request = ProductRequest {
        purpose: Some("x".repeat(201)),
        ..ProductRequest::new(Uuid::nil(), dec!(2000), 36, "EUR")
    };
    let errors = personal_loan_validator().validate(&request);
    assert_eq!(["customer.required", "purpose.length"], *codes(&errors));
}
