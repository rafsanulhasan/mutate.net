//! The currencies the bank holds accounts in.

const PLACES: [(&str, u32); 6] = [
    ("EUR", 2),
    ("USD", 2),
    ("GBP", 2),
    ("CHF", 2),
    ("JPY", 0),
    ("SEK", 2),
];

pub const DEFAULT: &str = "EUR";

pub fn is_supported(code: &str) -> bool {
    places(code).is_some()
}

pub fn decimal_places(code: &str) -> u32 {
    places(code).unwrap_or(2)
}

pub fn all() -> impl Iterator<Item = &'static str> {
    PLACES.iter().map(|&(currency, _)| currency)
}

fn places(code: &str) -> Option<u32> {
    PLACES
        .iter()
        .find(|&&(currency, _)| currency == code)
        .map(|&(_, places)| places)
}
