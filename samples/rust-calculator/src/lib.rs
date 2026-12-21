//! A small calculator, the sample that mutate.net's Rust support is tested against.

pub fn add(a: i64, b: i64) -> i64 {
    a + b
}

pub fn divide(a: f64, b: f64) -> Result<f64, String> {
    if b == 0.0 {
        return Err("Division by zero".to_string());
    }

    Ok(a / b)
}

pub fn is_even(value: i64) -> bool {
    value % 2 == 0
}

pub fn clamp(value: i64, min: i64, max: i64) -> i64 {
    if value < min {
        return min;
    }

    if value > max { max } else { value }
}

pub fn describe(value: i64) -> String {
    if value < 0 {
        return "negative".to_string();
    }

    if value == 0 {
        return "zero".to_string();
    }

    format!("positive {value}")
}

pub fn largest(values: &[i64]) -> Option<i64> {
    values.iter().copied().max()
}

pub fn sum(values: &[i64]) -> i64 {
    let mut total = 0;
    for value in values {
        total += value;
    }

    total
}

pub fn apply(operator: char, a: i64, b: i64) -> Option<i64> {
    match operator {
        '+' => Some(a + b),
        '-' => Some(a - b),
        '*' if !(a == 0 && b == 0) => Some(a * b),
        _ => None,
    }
}

pub fn power(value: i64, exponent: i64) -> i64 {
    let mut result: i64 = 1;
    let mut i = 0;
    while i < exponent {
        result = result.wrapping_mul(value);
        i += 1;
    }

    result
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn adds() {
        assert_eq!(add(2, 3), 5);
    }

    #[test]
    fn divides() {
        assert_eq!(divide(6.0, 3.0), Ok(2.0));
        assert!(divide(1.0, 0.0).is_err());
    }

    #[test]
    fn finds_even_numbers() {
        assert!(is_even(4));
    }

    #[test]
    fn clamps() {
        assert_eq!(clamp(5, 0, 10), 5);
        assert_eq!(clamp(-5, 0, 10), 0);
        assert_eq!(clamp(15, 0, 10), 10);
    }

    #[test]
    fn describes() {
        assert_eq!(describe(-1), "negative");
        assert_eq!(describe(3), "positive 3");
    }

    #[test]
    fn raises_to_a_power() {
        assert_eq!(power(2, 10), 1024);
    }
}
