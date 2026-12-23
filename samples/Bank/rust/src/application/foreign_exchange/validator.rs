use rust_decimal::{Decimal, dec};

use crate::application::{ProductRequest, Validator};
use crate::domain::currencies;

pub const MAX_AMOUNT: Decimal = dec!(1_000_000);
pub const MIN_TERM: i32 = 0;
pub const MAX_TERM: i32 = 0;

pub fn foreign_exchange_validator() -> Validator<ProductRequest> {
    Validator::new()
        .rule(
            |r: &ProductRequest| !r.customer_id.is_nil(),
            "customer.required",
            "A customer is required.",
        )
        .rule(
            |r| r.amount > Decimal::ZERO,
            "amount.positive",
            "The amount must be positive.",
        )
        .rule(
            |r| r.amount <= MAX_AMOUNT,
            "amount.max",
            format!("The amount may not exceed {MAX_AMOUNT}."),
        )
        .rule(
            |r| r.term_months >= MIN_TERM && r.term_months <= MAX_TERM,
            "term.range",
            format!("The term must be {MIN_TERM} to {MAX_TERM} months."),
        )
        .rule(
            |r| currencies::is_supported(&r.currency),
            "currency.unsupported",
            "The currency is not supported.",
        )
        .rule(
            |r| {
                r.purpose
                    .as_ref()
                    .is_none_or(|purpose| purpose.chars().count() <= 200)
            },
            "purpose.length",
            "The purpose is too long.",
        )
}
