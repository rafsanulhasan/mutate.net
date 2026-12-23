use crate::{CalculatorError, Result, Token, TokenKind};

const SYMBOLS: &str = "+-*/%^!(),=";

/// Splits an expression into numbers, names and symbols.
pub fn tokenize(text: &str) -> Result<Vec<Token>> {
    let text: Vec<char> = text.chars().collect();
    let mut tokens = Vec::new();
    let mut position = 0;
    while position < text.len() {
        let c = text[position];
        if c == ' ' || c == '\t' {
            position += 1;
        } else if is_digit(c) || c == '.' {
            let end = number_end(&text, position);
            let number: String = text[position..end].iter().collect();
            let Ok(value) = number.parse() else {
                return Err(CalculatorError::new(format!("'{number}' is not a number")));
            };
            tokens.push(Token::new(TokenKind::Number, number, value, position));
            position = end;
        } else if is_letter(c) {
            let mut end = position + 1;
            while end < text.len() && (is_letter(text[end]) || is_digit(text[end])) {
                end += 1;
            }
            let name: String = text[position..end].iter().collect();
            tokens.push(Token::new(TokenKind::Name, name, 0.0, position));
            position = end;
        } else if SYMBOLS.contains(c) {
            tokens.push(Token::new(TokenKind::Symbol, c, 0.0, position));
            position += 1;
        } else {
            return Err(CalculatorError::new(format!(
                "unexpected '{c}' at {position}"
            )));
        }
    }

    tokens.push(Token::new(TokenKind::End, "", 0.0, text.len()));
    Ok(tokens)
}

/// The end of digits, an optional fraction and an optional exponent ("12.5e-3").
fn number_end(text: &[char], start: usize) -> usize {
    let mut end = start;
    while end < text.len() && (is_digit(text[end]) || text[end] == '.') {
        end += 1;
    }

    if end < text.len() && text[end] == 'e' {
        let mut digits = end + 1;
        if digits < text.len() && (text[digits] == '+' || text[digits] == '-') {
            digits += 1;
        }

        if digits < text.len() && is_digit(text[digits]) {
            end = digits;
            while end < text.len() && is_digit(text[end]) {
                end += 1;
            }
        }
    }

    end
}

fn is_digit(c: char) -> bool {
    c.is_ascii_digit()
}

fn is_letter(c: char) -> bool {
    c.is_ascii_alphabetic() || c == '_'
}
