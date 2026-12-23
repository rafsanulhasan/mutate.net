//! Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
//! parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.

use calculator::{CalculatorSession, number_bases};

use crate::assert_message;

#[track_caller]
fn type_lines(session: &mut CalculatorSession, lines: &[&str]) -> Vec<f64> {
    lines
        .iter()
        .map(|line| session.evaluate(line).unwrap())
        .collect()
}

#[test]
fn a_right_triangle() {
    let results = type_lines(
        &mut CalculatorSession::new(),
        &[
            "a = 3",
            "b = 4",
            "c = sqrt(a ^ 2 + b ^ 2)",
            "round(sin(1) ^ 2 + cos(1) ^ 2, 12)",
            "cos(1)",
            "c * +-2",
        ],
    );
    assert_eq!([3.0, 4.0, 5.0, 1.0, 0.5403023058681398, -10.0], *results);
}

#[test]
fn a_loan_of_1000_over_3_years() {
    let mut session = CalculatorSession::new();
    type_lines(
        &mut session,
        &[
            "rate = 0.069 / 12",
            "growth = (1 + rate) ^ 36",
            "payment = round(1000 * rate * growth / (growth - 1), 2)",
        ],
    );
    assert_eq!(30.83, session.answer());
    session.memory_add();
    let interest = session.evaluate("round(payment * 36 - 1000, 2)");
    assert_eq!(Ok(109.88), interest);
    assert_eq!(30.83, session.memory_recall());
    assert_eq!(4, session.history().len());
}

#[test]
fn circles_and_growth_use_the_constants() {
    let results = type_lines(
        &mut CalculatorSession::new(),
        &["A = 2", "round(pi * A ^ 2, 2)", "round(e ^ A, 2)"],
    );
    assert_eq!([2.0, 12.57, 7.39], *results);
}

#[test]
fn numbers_in_other_bases() {
    let mut session = CalculatorSession::new();
    let answer = session.evaluate("2 ^ 8 - 1").unwrap() as i64;
    let formatted = |base| number_bases::format(answer, base).unwrap();
    assert_eq!("11111111", formatted(2));
    assert_eq!("FF", formatted(16));
    let parsed = number_bases::parse("ff", 16).unwrap();
    assert_eq!(session.answer(), parsed as f64);
}

#[test]
fn whole_numbers() {
    let results = type_lines(
        &mut CalculatorSession::new(),
        &[
            "lcm(0, 0)",
            "lcm(0, 5)",
            "lcm(5, 0)",
            "gcd(0, 7)",
            "lcm(-4, 6)",
            "5!",
        ],
    );
    assert_eq!([0.0, 0.0, 0.0, 7.0, 12.0, 120.0], *results);
}

#[test]
fn a_mistake_is_explained_and_leaves_the_worksheet_as_it_was() {
    for (line, message) in [
        ("sqrt(-1)", "the root of a negative number is not real"),
        ("ln(0)", "the logarithm is not defined"),
        ("log(2, 1)", "the logarithm is not defined"),
        ("(-1)!", "the factorial needs a whole number from 0 to 170"),
        ("171!", "the factorial needs a whole number from 0 to 170"),
        ("2.5!", "the factorial needs a whole number from 0 to 170"),
        ("(-8) ^ 0.5", "the power is not a real number"),
        ("round(1, 16)", "round to 0 to 15 digits"),
        ("round(1, -1)", "round to 0 to 15 digits"),
        ("round(1, 2, 3)", "wrong number of arguments for 'round'"),
        ("round()", "wrong number of arguments for 'round'"),
        ("log()", "wrong number of arguments for 'log'"),
        ("lcm(1)", "wrong number of arguments for 'lcm'"),
        ("lcm(1, 2, 3)", "wrong number of arguments for 'lcm'"),
        ("gcd(1, 2, 3)", "wrong number of arguments for 'gcd'"),
        ("mean()", "at least one value is needed"),
        ("min()", "at least one value is needed"),
        ("max()", "at least one value is needed"),
        ("median()", "at least one value is needed"),
        ("stdev()", "at least one value is needed"),
        ("1.2.3", "'1.2.3' is not a number"),
        ("2 $ 3", "unexpected '$' at 2"),
    ] {
        let mut session = CalculatorSession::new();
        type_lines(&mut session, &["x = 5"]);
        assert_message(message, session.evaluate(line));
        assert!(session.evaluate(&format!("x = {line}")).is_err(), "{line}");
        assert_eq!(5.0, session.answer(), "{line}");
        assert_eq!(Ok(5.0), session.evaluate("x"), "{line}");
        let history = session.history().iter();
        let expressions: Vec<&str> = history.map(|entry| entry.expression.as_str()).collect();
        assert_eq!(["x = 5", "x"], *expressions, "{line}");
    }
}
