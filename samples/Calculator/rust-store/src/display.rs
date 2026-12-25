use std::rc::Rc;

use yewdux::{Reducer, Store};

/// How numbers are shown.
#[derive(Debug, Clone, PartialEq, Store)]
pub struct Display {
    pub digits: u8,
    pub grouped: bool,
}

impl Default for Display {
    fn default() -> Self {
        Self {
            digits: 10,
            grouped: false,
        }
    }
}

pub enum DisplayAction {
    Digits(u8),
    ToggleGrouping,
}

impl Reducer<Display> for DisplayAction {
    fn apply(self, mut display: Rc<Display>) -> Rc<Display> {
        let next = Rc::make_mut(&mut display);
        match self {
            DisplayAction::Digits(digits) => next.digits = digits,
            DisplayAction::ToggleGrouping => next.grouped = !next.grouped,
        }

        display
    }
}
