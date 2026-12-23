use calculator::{Token, TokenKind, tokenize};

use crate::assert_message;

fn texts(text: &str) -> Vec<String> {
    let tokens = tokenize(text).unwrap();
    tokens.into_iter().map(|token| token.text).collect()
}

#[test]
fn reads_a_number() {
    for (text, value) in [
        ("7", 7.0),
        ("12.5", 12.5),
        (".5", 0.5),
        ("2e3", 2000.0),
        ("25e-1", 2.5),
        ("1e+2", 100.0),
        ("90", 90.0),
    ] {
        let expected = vec![
            Token::new(TokenKind::Number, text, value, 0),
            Token::new(TokenKind::End, "", 0.0, text.len()),
        ];
        assert_eq!(Ok(expected), tokenize(text));
    }
}

#[test]
fn splits_names_numbers_and_symbols() {
    let text = "x_1 +\t2*Zz(a9)";
    let tokens = tokenize(text).unwrap();
    let positions: Vec<usize> = tokens.iter().map(|token| token.position).collect();

    assert_eq!(
        ["x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""],
        *texts(text)
    );
    assert_eq!([0, 4, 6, 7, 8, 10, 11, 13, 14], *positions);
    assert_eq!(TokenKind::Name, tokens[0].kind);
    assert_eq!(TokenKind::Symbol, tokens[1].kind);
}

#[test]
fn an_e_without_digits_is_a_name() {
    assert_eq!(["2", "e", ""], *texts("2e"));
    assert_eq!(["2", "e", "+", ""], *texts("2e+"));
}

#[test]
fn rejects_what_it_does_not_know() {
    for (text, message) in [
        ("1.2.3", "'1.2.3' is not a number"),
        (".", "'.' is not a number"),
        ("1 # 2", "unexpected '#' at 2"),
    ] {
        assert_message(message, tokenize(text));
    }
}
