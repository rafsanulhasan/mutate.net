use calculator::arithmetic::*;

use crate::{assert_close, assert_message};

#[test]
fn divides() {
    assert_eq!(Ok(2.5), divide(5.0, 2.0));
    assert_message("cannot divide by zero", divide(5.0, 0.0));
}

#[test]
fn the_remainder_has_the_sign_of_the_divisor() {
    assert_eq!(Ok(1.0), modulo(7.0, 3.0));
    assert_eq!(Ok(-2.0), modulo(7.0, -3.0));
    assert!(modulo(7.0, 0.0).is_err());
}

#[test]
fn raises_to_a_power() {
    assert_eq!(Ok(1024.0), power(2.0, 10.0));
    assert_eq!(Ok(0.0), power(0.0, 2.0));
    assert_eq!(Ok(1.0), power(0.0, 0.0));
    assert_message("cannot divide by zero", power(0.0, -1.0));
    assert_message("the power is not a real number", power(-8.0, 0.5));
}

#[test]
fn takes_roots() {
    assert_eq!(Ok(3.0), square_root(9.0));
    assert_eq!(Ok(0.0), square_root(0.0));
    assert!(square_root(-1.0).is_err());
}

#[test]
fn takes_logarithms() {
    assert_close(5.0, logarithm(32.0, 2.0).unwrap(), "log2 of 32");
    assert_close(-1.0, logarithm(2.0, 0.5).unwrap(), "log0.5 of 2");
}

#[test]
fn some_logarithms_are_not_defined() {
    for (value, base) in [
        (0.0, 10.0),
        (-1.0, 10.0),
        (5.0, 0.0),
        (5.0, -2.0),
        (5.0, 1.0),
    ] {
        assert!(logarithm(value, base).is_err(), "log{base} of {value}");
    }
}

#[test]
fn takes_factorials() {
    for (value, expected) in [(0.0, 1.0), (1.0, 1.0), (5.0, 120.0), (10.0, 3628800.0)] {
        assert_eq!(Ok(expected), factorial(value), "{value}!");
    }
}

#[test]
fn the_factorial_needs_a_whole_number_in_range() {
    assert!(factorial(170.0).unwrap().is_finite());
    assert!(factorial(171.0).is_err());
    assert!(factorial(-1.0).is_err());
    assert!(factorial(2.5).is_err());
}

#[test]
fn finds_the_greatest_common_divisor() {
    for (left, right, expected) in [(12, 18, 6), (-12, 18, 6), (17, 5, 1), (0, 4, 4), (4, 0, 4)] {
        assert_eq!(
            expected,
            greatest_common_divisor(left, right),
            "gcd({left}, {right})"
        );
    }
}

#[test]
fn finds_the_least_common_multiple() {
    for (left, right, expected) in [(4, 6, 12), (-4, 6, 12), (0, 6, 0), (6, 0, 0)] {
        assert_eq!(
            expected,
            least_common_multiple(left, right),
            "lcm({left}, {right})"
        );
    }
}

#[test]
fn rounds_half_away_from_zero() {
    for (value, digits, expected) in [
        (2.5, 0, 3.0),
        (-2.5, 0, -3.0),
        (2.4, 0, 2.0),
        (1.25, 1, 1.3),
        (1234.5678, 2, 1234.57),
        (0.0, 3, 0.0),
    ] {
        let what = format!("{value} to {digits} digits");
        assert_close(expected, round(value, digits).unwrap(), &what);
    }
}

#[test]
fn rounds_to_0_to_15_digits() {
    assert_eq!(Ok(1.0), round(1.0, 15));
    assert!(round(1.0, -1).is_err());
    assert!(round(1.0, 16).is_err());
}

#[test]
fn knows_primes() {
    for (value, expected) in [
        (-3, false),
        (1, false),
        (2, true),
        (3, true),
        (4, false),
        (9, false),
        (97, true),
    ] {
        assert_eq!(expected, is_prime(value), "{value}");
    }
}
