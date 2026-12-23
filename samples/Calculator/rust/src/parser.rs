use std::collections::HashMap;

use crate::{CalculatorError, Result, Token, TokenKind, arithmetic, functions};

/// Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
/// then ^ (right to left), then !.
pub struct Parser<'a> {
    tokens: &'a [Token],
    variables: &'a HashMap<String, f64>,
    next: usize,
}

impl<'a> Parser<'a> {
    /// The tokens must end with a [`TokenKind::End`] token, as those of [`tokenize`](crate::tokenize) do.
    pub fn new(tokens: &'a [Token], variables: &'a HashMap<String, f64>) -> Self {
        Self {
            tokens,
            variables,
            next: 0,
        }
    }

    pub fn evaluate(mut self) -> Result<f64> {
        let value = self.sum()?;
        let current = self.current();
        if current.kind != TokenKind::End {
            return Err(unexpected(current));
        }

        Ok(value)
    }

    fn current(&self) -> &'a Token {
        &self.tokens[self.next]
    }

    fn sum(&mut self) -> Result<f64> {
        let mut value = self.product()?;
        loop {
            if self.accept("+") {
                value += self.product()?;
            } else if self.accept("-") {
                value -= self.product()?;
            } else {
                return Ok(value);
            }
        }
    }

    fn product(&mut self) -> Result<f64> {
        let mut value = self.signed()?;
        loop {
            if self.accept("*") {
                value *= self.signed()?;
            } else if self.accept("/") {
                value = arithmetic::divide(value, self.signed()?)?;
            } else if self.accept("%") {
                value = arithmetic::modulo(value, self.signed()?)?;
            } else {
                return Ok(value);
            }
        }
    }

    fn signed(&mut self) -> Result<f64> {
        if self.accept("-") {
            return Ok(-self.signed()?);
        }

        if self.accept("+") {
            return self.signed();
        }

        self.power()
    }

    fn power(&mut self) -> Result<f64> {
        let value = self.postfix()?;
        if self.accept("^") {
            arithmetic::power(value, self.signed()?)
        } else {
            Ok(value)
        }
    }

    fn postfix(&mut self) -> Result<f64> {
        let mut value = self.primary()?;
        while self.accept("!") {
            value = arithmetic::factorial(value)?;
        }

        Ok(value)
    }

    fn primary(&mut self) -> Result<f64> {
        let token = self.current();
        if token.kind == TokenKind::Number {
            self.next += 1;
            return Ok(token.value);
        }

        if token.kind == TokenKind::Name {
            self.next += 1;
            return if self.accept("(") {
                functions::call(&token.text, &self.arguments()?)
            } else {
                self.variable(&token.text)
            };
        }

        if self.accept("(") {
            let value = self.sum()?;
            self.expect(")")?;
            return Ok(value);
        }

        Err(if token.kind == TokenKind::End {
            CalculatorError::new("the expression is not complete")
        } else {
            unexpected(token)
        })
    }

    fn arguments(&mut self) -> Result<Vec<f64>> {
        let mut arguments = Vec::new();
        if self.accept(")") {
            return Ok(arguments);
        }

        loop {
            arguments.push(self.sum()?);
            if !self.accept(",") {
                break;
            }
        }

        self.expect(")")?;
        Ok(arguments)
    }

    fn variable(&self, name: &str) -> Result<f64> {
        self.variables
            .get(name)
            .copied()
            .ok_or_else(|| CalculatorError::new(format!("unknown name '{name}'")))
    }

    fn accept(&mut self, symbol: &str) -> bool {
        let current = self.current();
        if current.kind == TokenKind::Symbol && current.text == symbol {
            self.next += 1;
            return true;
        }

        false
    }

    fn expect(&mut self, symbol: &str) -> Result<()> {
        if !self.accept(symbol) {
            return Err(CalculatorError::new(format!(
                "expected '{symbol}' at {}",
                self.current().position
            )));
        }

        Ok(())
    }
}

fn unexpected(token: &Token) -> CalculatorError {
    CalculatorError::new(format!("unexpected '{}' at {}", token.text, token.position))
}
