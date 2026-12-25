use std::rc::Rc;

use calculator::{HISTORY_LIMIT, HistoryEntry};
use calculator_store::{CalculatorAction, CalculatorState, Display, DisplayAction, evaluate};
use yew::Reducible;
use yewdux::Dispatch;

fn entry(expression: &str, result: f64) -> HistoryEntry {
    HistoryEntry {
        expression: expression.to_string(),
        result,
    }
}

fn state() -> CalculatorState {
    CalculatorState {
        answer: 4.0,
        memory: 10.0,
        history: vec![entry("2 + 2", 4.0)],
        error: Some("earlier".to_string()),
    }
}

fn next(state: CalculatorState, action: CalculatorAction) -> CalculatorState {
    (*Rc::new(state).reduce(action)).clone()
}

#[test]
fn shows_and_remembers_an_answer() {
    let after = next(state(), evaluate(&state(), " ans * 2 "));
    let history = vec![entry("2 + 2", 4.0), entry("ans * 2", 8.0)];
    assert_eq!(
        after,
        CalculatorState {
            answer: 8.0,
            history,
            error: None,
            ..state()
        }
    );
}

#[test]
fn drops_the_oldest_line_of_a_full_history() {
    let history: Vec<_> = (0..HISTORY_LIMIT)
        .map(|i| entry(&i.to_string(), i as f64))
        .collect();
    let after = next(
        CalculatorState {
            history: history.clone(),
            ..state()
        },
        evaluate(&state(), "20"),
    );
    assert_eq!(after.history[..HISTORY_LIMIT - 1], history[1..]);
    assert_eq!(after.history.last(), Some(&entry("20", 20.0)));
}

#[test]
fn shows_a_failure() {
    let after = next(state(), evaluate(&state(), "1 / 0"));
    assert!(after.error.is_some() && after.error != state().error);
    assert_eq!(
        CalculatorState {
            error: None,
            ..after
        },
        CalculatorState {
            error: None,
            ..state()
        }
    );
}

#[test]
fn adds_to_clears_and_recalls_the_memory() {
    assert_eq!(
        next(state(), CalculatorAction::MemoryAdd),
        CalculatorState {
            memory: 14.0,
            ..state()
        }
    );
    assert_eq!(
        next(state(), CalculatorAction::MemoryClear),
        CalculatorState {
            memory: 0.0,
            ..state()
        }
    );
    assert_eq!(
        next(state(), CalculatorAction::MemoryRecall),
        CalculatorState {
            answer: 10.0,
            ..state()
        }
    );
}

#[test]
fn clears_the_history() {
    assert_eq!(
        next(state(), CalculatorAction::ClearHistory),
        CalculatorState {
            history: vec![],
            ..state()
        }
    );
}

#[test]
fn changes_how_numbers_are_shown() {
    let dispatch = Dispatch::<Display>::new(&yewdux::Context::new());
    assert_eq!(
        *dispatch.get(),
        Display {
            digits: 10,
            grouped: false
        }
    );
    dispatch.apply(DisplayAction::Digits(3));
    dispatch.apply(DisplayAction::ToggleGrouping);
    assert_eq!(
        *dispatch.get(),
        Display {
            digits: 3,
            grouped: true
        }
    );
}
