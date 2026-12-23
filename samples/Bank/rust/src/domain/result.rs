use std::fmt;

use super::DomainError;

/// A validation or business error, by code.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Error {
    pub code: String,
    pub message: String,
}

impl Error {
    pub fn new(code: impl Into<String>, message: impl Into<String>) -> Self {
        Self {
            code: code.into(),
            message: message.into(),
        }
    }

    pub fn not_found(what: &str) -> Self {
        Self::new(format!("{what}.notFound"), format!("{what} was not found."))
    }
}

/// Everything that is wrong with a request: one error or more.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Errors(Vec<Error>);

/// The outcome of an operation that can fail on business rules.
pub type Result<T, E = Errors> = std::result::Result<T, E>;

impl Errors {
    pub fn has(&self, code: &str) -> bool {
        self.0.iter().any(|error| error.code == code)
    }
}

impl From<Error> for Errors {
    fn from(error: Error) -> Self {
        Self(vec![error])
    }
}

impl From<Vec<Error>> for Errors {
    fn from(errors: Vec<Error>) -> Self {
        Self(errors)
    }
}

impl From<DomainError> for Errors {
    fn from(error: DomainError) -> Self {
        Error::new("domain.rule", error.to_string()).into()
    }
}

impl fmt::Display for Errors {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let codes: Vec<&str> = self.0.iter().map(|error| error.code.as_str()).collect();
        f.write_str(&codes.join(", "))
    }
}

impl std::error::Error for Errors {}
