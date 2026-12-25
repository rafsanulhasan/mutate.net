//! The calculator's state for Yew: a `Reducible` for `use_reducer`, and a Yewdux store for the settings.

mod calculator_state;
mod display;

pub use calculator_state::{CalculatorAction, CalculatorState, evaluate};
pub use display::{Display, DisplayAction};
