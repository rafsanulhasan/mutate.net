use calculator::{CalculatorSession, HISTORY_LIMIT, HistoryEntry};

use crate::assert_message;

#[test]
fn keeps_the_last_answer() {
    let mut session = CalculatorSession::new();
    assert_eq!(0.0, session.answer());
    session.evaluate("6 * 7").unwrap();
    assert_eq!(42.0, session.answer());
    assert_eq!(Ok(43.0), session.evaluate("ans + 1"));
}

#[test]
fn keeps_variables() {
    let mut session = CalculatorSession::new();
    assert_eq!(Ok(6.0), session.evaluate("x = 2 * 3"));
    assert_eq!(Ok(36.0), session.evaluate("x ^ 2"));
    assert_eq!(Ok(7.0), session.evaluate("x = x + 1"));
    assert_eq!(Ok(7.0), session.evaluate("x"));
}

#[test]
fn constants_cannot_be_changed() {
    for name in ["pi", "e", "ans"] {
        let result = CalculatorSession::new().evaluate(&format!("{name} = 1"));
        assert_message(&format!("'{name}' cannot be changed"), result);
    }
}

#[test]
fn an_assignment_needs_a_name_and_a_value() {
    let mut session = CalculatorSession::new();
    assert!(session.evaluate("1 = 2").is_err());
    assert!(session.evaluate("x =").is_err());
}

#[test]
fn the_memory_adds_subtracts_recalls_and_clears() {
    let mut session = CalculatorSession::new();
    session.evaluate("5").unwrap();
    session.memory_add();
    session.memory_add();
    session.evaluate("3").unwrap();
    session.memory_subtract();
    assert_eq!(7.0, session.memory());
    assert_eq!(7.0, session.memory_recall());
    assert_eq!(7.0, session.answer());
    session.memory_clear();
    assert_eq!(0.0, session.memory());
}

#[test]
fn keeps_a_history() {
    let mut session = CalculatorSession::new();
    session.evaluate(" 1 + 1 ").unwrap();
    session.evaluate("y = 5").unwrap();
    let expected = [("1 + 1", 2.0), ("y = 5", 5.0)].map(|(expression, result)| HistoryEntry {
        expression: expression.to_string(),
        result,
    });
    assert_eq!(expected, session.history());
    session.clear_history();
    assert!(session.history().is_empty());
}

#[test]
fn the_history_drops_its_oldest_line() {
    let mut session = CalculatorSession::new();
    for i in 1..=HISTORY_LIMIT {
        session.evaluate(&i.to_string()).unwrap();
    }

    assert_eq!(20, session.history().len());
    assert_eq!(1.0, session.history()[0].result);
    session.evaluate("21").unwrap();
    assert_eq!(20, session.history().len());
    assert_eq!(2.0, session.history()[0].result);
    assert_eq!(21.0, session.history()[19].result);
}
