use std::collections::HashMap;
use std::f64::consts;
use std::rc::Rc;

use calculator::{HISTORY_LIMIT, HistoryEntry, Parser, tokenize};
use yew::Reducible;

/// What a calculator shows: the last answer, the memory key, the history and the last error.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct CalculatorState {
    pub answer: f64,
    pub memory: f64,
    pub history: Vec<HistoryEntry>,
    pub error: Option<String>,
}

pub enum CalculatorAction {
    Evaluated(HistoryEntry),
    Failed(String),
    MemoryAdd,
    MemoryClear,
    MemoryRecall,
    ClearHistory,
}

impl Reducible for CalculatorState {
    type Action = CalculatorAction;

    fn reduce(self: Rc<Self>, action: CalculatorAction) -> Rc<Self> {
        let mut next = (*self).clone();
        match action {
            CalculatorAction::Evaluated(entry) => {
                next.answer = entry.result;
                next.error = None;
                next.history.push(entry);
                if next.history.len() > HISTORY_LIMIT {
                    next.history.remove(0);
                }
            }
            CalculatorAction::Failed(message) => next.error = Some(message),
            CalculatorAction::MemoryAdd => next.memory += next.answer,
            CalculatorAction::MemoryClear => next.memory = 0.0,
            CalculatorAction::MemoryRecall => next.answer = next.memory,
            CalculatorAction::ClearHistory => next.history.clear(),
        }

        Rc::new(next)
    }
}

/// Works an expression out and gives the action that tells the state about it.
pub fn evaluate(state: &CalculatorState, expression: &str) -> CalculatorAction {
    let variables = HashMap::from([
        ("pi".to_string(), consts::PI),
        ("e".to_string(), consts::E),
        ("ans".to_string(), state.answer),
    ]);
    let result =
        tokenize(expression).and_then(|tokens| Parser::new(&tokens, &variables).evaluate());
    match result {
        Ok(result) => CalculatorAction::Evaluated(HistoryEntry {
            expression: expression.trim().to_string(),
            result,
        }),
        Err(error) => CalculatorAction::Failed(error.to_string()),
    }
}
