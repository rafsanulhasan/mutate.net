//! The parser and the functions, without a session around them.

use std::collections::HashMap;
use std::f64::consts;

use calculator::{Parser, Result, tokenize};

use crate::{assert_close, assert_message};

fn evaluate(expression: &str) -> Result<f64> {
    let constants = HashMap::from([("pi".to_string(), consts::PI), ("e".to_string(), consts::E)]);
    Parser::new(&tokenize(expression)?, &constants).evaluate()
}

#[test]
fn evaluates() {
    for (expression, expected) in [
        ("1 + 2", 3.0),
        ("7 - 2 - 1", 4.0),
        ("2 + 3 * 4", 14.0),
        ("(2 + 3) * 4", 20.0),
        ("12 / 4 / 3", 1.0),
        ("7 % 4", 3.0),
        ("-7 % 4", 1.0),
        ("-3 + 5", 2.0),
        ("+3", 3.0),
        ("--3", 3.0),
        ("2 ^ 3 ^ 2", 512.0),
        ("-2 ^ 2", -4.0),
        ("2 ^ -1", 0.5),
        ("3! + 1", 7.0),
        ("3!!", 720.0),
        ("2 * pi", consts::TAU),
    ] {
        let actual = evaluate(expression).unwrap();
        assert_close(expected, actual, expression);
    }
}

#[test]
fn calls_functions() {
    for (expression, expected) in [
        ("sqrt(16)", 4.0),
        ("abs(-3)", 3.0),
        ("sin(0)", 0.0),
        ("cos(0)", 1.0),
        ("tan(0)", 0.0),
        ("sin(1)", 0.8414709848078965),
        ("tan(1)", 1.5574077246549023),
        ("ln(e)", 1.0),
        ("log(1000)", 3.0),
        ("log(8, 2)", 3.0),
        ("round(2.5)", 3.0),
        ("round(2.345, 1)", 2.3),
        ("gcd(12, 18)", 6.0),
        ("lcm(4, 6)", 12.0),
        ("sum()", 0.0),
        ("sum(1, 2, 3)", 6.0),
        ("mean(1, 2, 6)", 3.0),
        ("median(5, 1, 3)", 3.0),
        ("stdev(2, 4, 4, 4, 5, 5, 7, 9)", 2.0),
        ("min(3, 1, 2)", 1.0),
        ("max(1, 3, 2)", 3.0),
    ] {
        let actual = evaluate(expression).unwrap();
        assert_close(expected, actual, expression);
    }
}

#[test]
fn explains_what_is_wrong() {
    for (expression, message) in [
        ("", "the expression is not complete"),
        ("1 +", "the expression is not complete"),
        ("1 2", "unexpected '2' at 2"),
        ("* 2", "unexpected '*' at 0"),
        ("(1 + 2", "expected ')' at 6"),
        ("sum(1, 2", "expected ')' at 8"),
        ("nope", "unknown name 'nope'"),
        ("nope(1)", "unknown function 'nope'"),
        ("sqrt(1, 2)", "wrong number of arguments for 'sqrt'"),
        ("sqrt()", "wrong number of arguments for 'sqrt'"),
        ("log(1, 2, 3)", "wrong number of arguments for 'log'"),
        ("gcd(1)", "wrong number of arguments for 'gcd'"),
        ("1 / 0", "cannot divide by zero"),
        ("1 % 0", "cannot divide by zero"),
    ] {
        assert_message(message, evaluate(expression));
    }
}
