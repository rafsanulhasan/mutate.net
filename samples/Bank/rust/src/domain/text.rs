//! Amounts and rates as text; halves round away from zero.

use rust_decimal::{Decimal, RoundingStrategy, dec};

/// "1234.50"
pub fn fixed(value: Decimal, places: u32) -> String {
    rounded(value, places).to_string()
}

/// "1,234.50"
pub fn grouped(value: Decimal, places: u32) -> String {
    let value = rounded(value, places);
    let digits = value.abs().to_string();
    let whole = digits.find('.').unwrap_or(digits.len());
    let mut text = String::new();
    for (index, c) in digits.chars().enumerate() {
        if index > 0 && index < whole && (whole - index).is_multiple_of(3) {
            text.push(',');
        }

        text.push(c);
    }

    if value < Decimal::ZERO {
        text.insert(0, '-');
    }

    text
}

/// "4.25 %"
pub fn percent(rate: Decimal) -> String {
    format!("{} %", grouped(rate * dec!(100), 2))
}

fn rounded(value: Decimal, places: u32) -> Decimal {
    let mut rounded = value.round_dp_with_strategy(places, RoundingStrategy::MidpointAwayFromZero);
    rounded.rescale(places);
    rounded
}
