//! What the scoring products and the lenders refuse once they know the customer.

use bank::application::ProductRequest;
use bank::domain::{Customer, Error, Errors};
use rust_decimal::{Decimal, dec};

use super::product::product;
use crate::fixture::{BankFixture, CustomerSpec};

/// Asks for a product; the errors when it is refused.
fn refusal(
    fixture: &BankFixture,
    code: &str,
    customer: &Customer,
    amount: Decimal,
    term: i32,
) -> Option<Errors> {
    let request = ProductRequest::new(customer.id, amount, term, "EUR");
    product(&fixture.bank, code).open(&request).err()
}

#[test]
fn a_large_amount_from_a_new_customer_abroad_is_blocked() {
    let fixture = BankFixture::empty();
    for (code, amount) in [
        ("PAY8", dec!(10_001)),
        ("FRA5", dec!(5001)),
        ("FOR15", dec!(20_001)),
        ("COM10", dec!(15_001)),
    ] {
        let customer = fixture.new_customer(CustomerSpec {
            country: "BE",
            ..CustomerSpec::default()
        });
        let blocked = Error::new("risk.blocked", "Blocked with a score of 80.");
        let refused = refusal(&fixture, code, &customer, amount, 0);
        assert_eq!(Some(blocked.into()), refused, "{code}");
    }
}

#[test]
fn a_medium_amount_from_a_new_customer_is_reviewed_unless_the_product_allows_more() {
    let fixture = BankFixture::empty();
    for (code, amount) in [
        ("PAY8", dec!(2501)),
        ("FRA5", dec!(1001)),
        ("FOR15", dec!(5001)),
        ("COM10", dec!(3001)),
    ] {
        let customer = fixture.new_customer(CustomerSpec::default());
        let refused = refusal(&fixture, code, &customer, amount, 0);
        let reviewed = refused.is_some_and(|errors| errors.has("review.required"));
        assert_eq!(code != "FOR15", reviewed, "{code}");
    }
}

#[test]
fn a_loan_must_fit_the_income() {
    let fixture = BankFixture::empty();
    for (code, term, expected) in [
        (
            "MOR8",
            60,
            "A payment of 217.76 is too high for the income.",
        ),
        (
            "PER12",
            60,
            "A payment of 234.23 is too high for the income.",
        ),
        (
            "CAR7",
            60,
            "A payment of 229.21 is too high for the income.",
        ),
        (
            "CRE10",
            36,
            "A payment of 415.40 is too high for the income.",
        ),
    ] {
        let customer = fixture.new_customer(CustomerSpec {
            income: dec!(400),
            ..CustomerSpec::default()
        });
        let unaffordable = Error::new("loan.unaffordable", expected);
        let refused = refusal(&fixture, code, &customer, dec!(12_000), term);
        assert_eq!(Some(unaffordable.into()), refused, "{code}");
    }
}
