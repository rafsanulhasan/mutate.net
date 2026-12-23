use std::collections::HashMap;
use std::f64::consts;

use crate::{CalculatorError, Parser, Result, TokenKind, tokenize};

pub const HISTORY_LIMIT: usize = 20;

/// One line of the history.
#[derive(Debug, Clone, PartialEq)]
pub struct HistoryEntry {
    pub expression: String,
    pub result: f64,
}

/// A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history.
#[derive(Debug, Clone)]
pub struct CalculatorSession {
    variables: HashMap<String, f64>,
    memory: f64,
    history: Vec<HistoryEntry>,
}

impl CalculatorSession {
    pub fn new() -> Self {
        Self {
            variables: HashMap::from([
                ("pi".to_string(), consts::PI),
                ("e".to_string(), consts::E),
                ("ans".to_string(), 0.0),
            ]),
            memory: 0.0,
            history: Vec::new(),
        }
    }

    pub fn memory(&self) -> f64 {
        self.memory
    }

    pub fn answer(&self) -> f64 {
        self.variables["ans"]
    }

    pub fn history(&self) -> &[HistoryEntry] {
        &self.history
    }

    /// Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x.
    pub fn evaluate(&mut self, expression: &str) -> Result<f64> {
        let tokens = tokenize(expression)?;
        let assigns =
            tokens.len() > 2 && tokens[0].kind == TokenKind::Name && tokens[1].text == "=";
        let name = &tokens[0].text;
        if assigns && is_reserved(name) {
            return Err(CalculatorError::new(format!("'{name}' cannot be changed")));
        }

        let formula = if assigns { &tokens[2..] } else { &tokens[..] };
        let result = Parser::new(formula, &self.variables).evaluate()?;
        if assigns {
            self.variables.insert(name.clone(), result);
        }

        self.variables.insert("ans".to_string(), result);
        self.remember(HistoryEntry {
            expression: expression.trim().to_string(),
            result,
        });
        Ok(result)
    }

    pub fn memory_add(&mut self) {
        self.memory += self.answer();
    }

    pub fn memory_subtract(&mut self) {
        self.memory -= self.answer();
    }

    pub fn memory_clear(&mut self) {
        self.memory = 0.0;
    }

    /// Makes the memory the last answer.
    pub fn memory_recall(&mut self) -> f64 {
        self.variables.insert("ans".to_string(), self.memory);
        self.memory
    }

    pub fn clear_history(&mut self) {
        self.history.clear();
    }

    fn remember(&mut self, entry: HistoryEntry) {
        self.history.push(entry);
        if self.history.len() > HISTORY_LIMIT {
            self.history.remove(0);
        }
    }
}

impl Default for CalculatorSession {
    fn default() -> Self {
        Self::new()
    }
}

fn is_reserved(name: &str) -> bool {
    name == "pi" || name == "e" || name == "ans"
}
