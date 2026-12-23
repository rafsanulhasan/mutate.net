//! Whole numbers in base 2 to 36.

use crate::{CalculatorError, Result};

const DIGITS: &[u8] = b"0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

pub fn format(value: i64, base: i64) -> Result<String> {
    require_base(base)?;
    if value == 0 {
        return Ok("0".to_string());
    }

    let mut text = String::new();
    let mut rest = value.abs();
    while rest > 0 {
        text.insert(0, char::from(DIGITS[(rest % base) as usize]));
        rest /= base;
    }

    if value < 0 {
        text.insert(0, '-');
    }

    Ok(text)
}

pub fn parse(text: &str, base: i64) -> Result<i64> {
    require_base(base)?;
    let negative = text.starts_with('-');
    let digits = if negative { &text[1..] } else { text };
    if digits.is_empty() {
        return Err(CalculatorError::new("a number needs digits"));
    }

    let mut value = 0;
    for c in digits.to_uppercase().chars() {
        let digit = digit_of(c)
            .filter(|&digit| digit < base)
            .ok_or_else(|| CalculatorError::new(format!("'{c}' is not a digit in base {base}")))?;
        value = value * base + digit;
    }

    Ok(if negative { -value } else { value })
}

fn digit_of(c: char) -> Option<i64> {
    let index = DIGITS.iter().position(|&digit| char::from(digit) == c)?;
    Some(index as i64)
}

fn require_base(base: i64) -> Result<()> {
    if base < 2 || base > 36 {
        return Err(CalculatorError::new("the base must be 2 to 36"));
    }

    Ok(())
}
