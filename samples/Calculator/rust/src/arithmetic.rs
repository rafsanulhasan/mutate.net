//! The operations behind the keys.

use crate::{CalculatorError, Result};

/// 170! is the largest factorial an `f64` holds.
pub const LARGEST_FACTORIAL: u32 = 170;

pub fn divide(left: f64, right: f64) -> Result<f64> {
    if right == 0.0 {
        return Err(CalculatorError::new("cannot divide by zero"));
    }

    Ok(left / right)
}

/// The remainder, with the sign of the divisor.
pub fn modulo(left: f64, right: f64) -> Result<f64> {
    if right == 0.0 {
        return Err(CalculatorError::new("cannot divide by zero"));
    }

    Ok(left - right * (left / right).floor())
}

pub fn power(value: f64, exponent: f64) -> Result<f64> {
    if value == 0.0 && exponent < 0.0 {
        return Err(CalculatorError::new("cannot divide by zero"));
    }

    let result = value.powf(exponent);
    if result.is_nan() {
        return Err(CalculatorError::new("the power is not a real number"));
    }

    Ok(result)
}

pub fn square_root(value: f64) -> Result<f64> {
    if value < 0.0 {
        return Err(CalculatorError::new(
            "the root of a negative number is not real",
        ));
    }

    Ok(value.sqrt())
}

pub fn logarithm(value: f64, base: f64) -> Result<f64> {
    if value <= 0.0 || base <= 0.0 || base == 1.0 {
        return Err(CalculatorError::new("the logarithm is not defined"));
    }

    Ok(value.ln() / base.ln())
}

pub fn factorial(value: f64) -> Result<f64> {
    if value < 0.0 || value != value.floor() || value > f64::from(LARGEST_FACTORIAL) {
        return Err(CalculatorError::new(format!(
            "the factorial needs a whole number from 0 to {LARGEST_FACTORIAL}"
        )));
    }

    let mut result = 1.0;
    let mut factor = 2.0;
    while factor <= value {
        result *= factor;
        factor += 1.0;
    }

    Ok(result)
}

pub fn greatest_common_divisor(left: i64, right: i64) -> i64 {
    let mut a = left.abs();
    let mut b = right.abs();
    while b != 0 {
        let rest = a % b;
        a = b;
        b = rest;
    }

    a
}

pub fn least_common_multiple(left: i64, right: i64) -> i64 {
    if left == 0 || right == 0 {
        return 0;
    }

    (left / greatest_common_divisor(left, right) * right).abs()
}

/// Rounds half away from zero.
pub fn round(value: f64, digits: i32) -> Result<f64> {
    if digits < 0 || digits > 15 {
        return Err(CalculatorError::new("round to 0 to 15 digits"));
    }

    let scale = 10_f64.powi(digits);
    let shifted = (value.abs() * scale + 0.5).floor() / scale;
    Ok(if value < 0.0 { -shifted } else { shifted })
}

pub fn is_prime(value: i64) -> bool {
    if value < 2 {
        return false;
    }

    let mut divisor = 2;
    while divisor * divisor <= value {
        if value % divisor == 0 {
            return false;
        }

        divisor += 1;
    }

    true
}
