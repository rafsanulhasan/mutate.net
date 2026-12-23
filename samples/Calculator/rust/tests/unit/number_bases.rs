use calculator::number_bases;

use crate::assert_message;

#[test]
fn formats_and_parses() {
    for (value, base, text) in [
        (10, 2, "1010"),
        (255, 16, "FF"),
        (-255, 16, "-FF"),
        (35, 36, "Z"),
        (0, 2, "0"),
    ] {
        assert_eq!(Ok(text.to_string()), number_bases::format(value, base));
        assert_eq!(Ok(value), number_bases::parse(text, base));
    }
}

#[test]
fn parses_lower_case() {
    assert_eq!(Ok(255), number_bases::parse("ff", 16));
}

#[test]
fn rejects_other_text() {
    for (text, base, message) in [
        ("", 10, "a number needs digits"),
        ("-", 10, "a number needs digits"),
        ("12", 2, "'2' is not a digit in base 2"),
        ("1?", 10, "'?' is not a digit in base 10"),
        ("1", 1, "the base must be 2 to 36"),
        ("1", 37, "the base must be 2 to 36"),
    ] {
        assert_message(message, number_bases::parse(text, base));
    }
}

#[test]
fn formats_in_base_2_to_36_only() {
    assert!(number_bases::format(1, 1).is_err());
    assert!(number_bases::format(1, 37).is_err());
}
