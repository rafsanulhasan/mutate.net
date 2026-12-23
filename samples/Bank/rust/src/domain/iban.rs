//! Builds and checks account numbers in IBAN form.

/// # Panics
///
/// When the country or bank code holds anything but letters and digits.
pub fn build(country: &str, bank: &str, number: u64) -> String {
    let country = country.to_ascii_uppercase();
    let bban = format!("{}{number:010}", bank.to_ascii_uppercase());
    let check = 98 - mod_97(&format!("{bban}{country}00"));
    format!("{country}{check:02}{bban}")
}

pub fn is_valid(iban: &str) -> bool {
    if iban.trim().is_empty() {
        return false;
    }

    let compact = iban.replace(' ', "").to_ascii_uppercase();
    if compact.len() < 15 || compact.len() > 34 {
        return false;
    }

    if !compact.chars().all(|c| c.is_ascii_alphanumeric()) {
        return false;
    }

    let (head, tail) = compact.split_at(4);
    mod_97(&format!("{tail}{head}")) == 1
}

/// The remainder of the number spelled by the text, with A as 10 up to Z as 35.
fn mod_97(text: &str) -> u32 {
    let mut rest = 0;
    for c in text.chars() {
        let value = c
            .to_digit(36)
            .expect("an IBAN holds letters and digits only");
        let shift = if value < 10 { 10 } else { 100 };
        rest = (rest * shift + value) % 97;
    }

    rest
}
