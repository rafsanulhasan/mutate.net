#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TokenKind {
    Number,
    Name,
    Symbol,
    End,
}

/// One piece of an expression, and where it starts.
#[derive(Debug, Clone, PartialEq)]
pub struct Token {
    pub kind: TokenKind,
    pub text: String,
    pub value: f64,
    pub position: usize,
}

impl Token {
    pub fn new(kind: TokenKind, text: impl Into<String>, value: f64, position: usize) -> Self {
        Self {
            kind,
            text: text.into(),
            value,
            position,
        }
    }
}
