//! A calculator: expressions, functions, statistics, number bases and a session with variables, memory and history.

pub mod arithmetic;
mod error;
pub mod functions;
pub mod number_bases;
mod parser;
mod session;
pub mod statistics;
mod token;
mod tokenizer;

pub use error::{CalculatorError, Result};
pub use parser::Parser;
pub use session::{CalculatorSession, HISTORY_LIMIT, HistoryEntry};
pub use token::{Token, TokenKind};
pub use tokenizer::tokenize;
