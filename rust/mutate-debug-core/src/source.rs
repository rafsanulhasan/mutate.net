//! A light reader of source text for the languages that compile to WebAssembly (C, C++, Rust, Go, Zig, ...). It only
//! splits text into operators, literals and names, so one reader serves them all. The debug information says where an
//! instruction comes from; this finds the operator there. An instruction whose place holds no operator it could have
//! been compiled from was made by the compiler (an address, a stack frame, a bounds check) and is not mutated.

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Kind {
    /// `+`, `-` and their assignments, between two operands.
    Additive,
    Multiply,
    Divide,
    Remainder,
    BitAnd,
    BitOr,
    BitXor,
    ShiftLeft,
    ShiftRight,
    /// `<`, `<=`, `>`, `>=`.
    Relational,
    /// `==`, `!=`.
    Equality,
    /// A `-` before its operand.
    Negate,
    /// A `!` before its operand.
    Not,
    Number,
    True,
    False,
    Name,
    Open,
    Close,
    /// `,`, `;`, `{` and `}`: an expression ends here.
    Stop,
    Other,
}

#[derive(Clone, Copy, Debug)]
pub struct Token {
    pub kind: Kind,
    pub start: usize,
    pub end: usize,
}

pub struct Source {
    pub text: String,
    pub tokens: Vec<Token>,
    lines: Vec<usize>,
    /// Byte ranges of test code inside the file (Rust's `#[cfg(test)] mod`).
    test_ranges: Vec<(usize, usize)>,
}

const OPERATORS: &[&str] = &[
    "<<=", ">>=", "...", "..=", "&^=", "->", "=>", "<-", ":=", "::", "==", "!=", "<=", ">=", "&&", "||", "+=", "-=", "*=", "/=", "%=",
    "&=", "|=", "^=", "<<", ">>", "++", "--", "..", "&^",
];

impl Source {
    pub fn new(text: String) -> Self {
        let tokens = tokenize(&text);
        let mut lines = vec![0];
        lines.extend(text.bytes().enumerate().filter(|(_, b)| *b == b'\n').map(|(i, _)| i + 1));
        let test_ranges = test_ranges(&text, &tokens);
        Self { text, tokens, lines, test_ranges }
    }

    pub fn text_of(&self, token: &Token) -> &str {
        &self.text[token.start..token.end]
    }

    pub fn is_test(&self, offset: usize) -> bool {
        self.test_ranges.iter().any(|(start, end)| (*start..*end).contains(&offset))
    }

    /// The 1-based line and column (in UTF-16 code units) of a byte offset.
    pub fn position(&self, offset: usize) -> (u32, u32) {
        let line = self.lines.partition_point(|start| *start <= offset) - 1;
        (line as u32 + 1, utf16(&self.text[self.lines[line]..offset]) + 1)
    }

    pub fn utf16_offset(&self, offset: usize) -> u32 {
        utf16(&self.text[..offset])
    }

    /// The tokens of the expression that starts at a 1-based line and byte column, outside its own brackets: what is
    /// inside them has its own place. Column 0 means the compiler only gave the line: then all tokens of the line.
    pub fn expression(&self, line: u32, column: u32) -> Vec<Token> {
        let Some(&line_start) = (line as usize).checked_sub(1).and_then(|l| self.lines.get(l)) else { return Vec::new() };
        if column == 0 {
            let line_end = self.lines.get(line as usize).copied().unwrap_or(self.text.len());
            return self.tokens.iter().filter(|t| t.start >= line_start && t.start < line_end).copied().collect();
        }

        let start = line_start + column as usize - 1;
        let first = self.tokens.partition_point(|t| t.end <= start);
        let mut found = Vec::new();
        let mut depth = 0;
        for token in &self.tokens[first..] {
            match token.kind {
                Kind::Open => depth += 1,
                Kind::Close => {
                    depth -= 1;
                    if depth < 0 {
                        break;
                    }
                }
                Kind::Stop if depth == 0 => break,
                _ if depth == 0 => found.push(*token),
                _ => {}
            }
        }

        found
    }

    /// The tokens inside the brackets that start at a 1-based line and byte column, or behind an `if` or a `while` there.
    pub fn condition(&self, line: u32, column: u32) -> Vec<Token> {
        let Some(&line_start) = (line as usize).checked_sub(1).and_then(|l| self.lines.get(l)) else { return Vec::new() };
        let start = line_start + (column as usize).saturating_sub(1);
        let mut at = self.tokens.partition_point(|t| t.start < start);
        if self.tokens.get(at).is_some_and(|t| t.start == start && matches!(self.text_of(t), "if" | "while")) {
            at += 1;
        }

        match self.tokens.get(at) {
            Some(open) if column > 0 && open.kind == Kind::Open => {
                let (line, column) = (self.lines.partition_point(|s| *s <= open.start), open.start);
                self.expression(line as u32, (column - self.lines[line - 1]) as u32 + 2)
            }
            _ => Vec::new(),
        }
    }

    /// The end of a call whose name is at `token`: its closing bracket.
    pub fn call_end(&self, token: &Token) -> Option<usize> {
        let at = self.tokens.partition_point(|t| t.start < token.end);
        let mut depth = 0;
        for next in &self.tokens[at..] {
            match next.kind {
                Kind::Open => depth += 1,
                Kind::Close => {
                    depth -= 1;
                    if depth == 0 {
                        return Some(next.end);
                    }
                }
                _ if depth == 0 => return None,
                _ => {}
            }
        }

        None
    }
}

fn utf16(text: &str) -> u32 {
    text.chars().map(|c| c.len_utf16() as u32).sum()
}

/// The value of an integer literal, with its digit separators and type suffix left out.
pub fn integer(text: &str) -> Option<i128> {
    let text: String = text.chars().filter(|c| !matches!(c, '_' | '\'')).collect::<String>().to_ascii_lowercase();
    let (digits, radix) = match text.get(..2) {
        Some("0x") => (&text[2..], 16),
        Some("0b") => (&text[2..], 2),
        Some("0o") => (&text[2..], 8),
        _ => (text.as_str(), 10),
    };
    let end = digits.find(|c: char| !c.is_digit(radix)).unwrap_or(digits.len());
    let suffix = &digits[end..];
    if end == 0
        || !(suffix.is_empty()
            || matches!(suffix, "u" | "l" | "ul" | "ll" | "ull" | "lu")
            || suffix.starts_with(['i', 'u']) && suffix[1..].parse::<u32>().is_ok()
            || matches!(suffix, "isize" | "usize"))
    {
        return None;
    }

    i128::from_str_radix(&digits[..end], radix).ok()
}

/// The value of a floating-point literal (or of an integer literal used as one).
pub fn float(text: &str) -> Option<f64> {
    let text: String = text.chars().filter(|c| *c != '_').collect();
    let text = text.strip_suffix("f64").or_else(|| text.strip_suffix("f32")).or_else(|| text.strip_suffix(['f', 'F'])).unwrap_or(&text);
    text.parse().ok()
}

fn tokenize(text: &str) -> Vec<Token> {
    let bytes = text.as_bytes();
    let mut tokens: Vec<Token> = Vec::new();
    let mut i = 0;
    while i < bytes.len() {
        let start = i;
        let b = bytes[i];
        if b.is_ascii_whitespace() {
            i += 1;
            continue;
        }

        if bytes[i..].starts_with(b"//") {
            i = text[i..].find('\n').map_or(bytes.len(), |n| i + n);
            continue;
        }

        if bytes[i..].starts_with(b"/*") {
            i = text[i + 2..].find("*/").map_or(bytes.len(), |n| i + n + 4);
            continue;
        }

        let kind = if let Some(end) = raw_string(text, i) {
            i = end;
            Kind::Other
        } else if b == b'"' {
            i = quoted(bytes, i, b'"');
            Kind::Other
        } else if b == b'\'' {
            i = character(text, i);
            Kind::Other
        } else if b == b'`' {
            i = text[i + 1..].find('`').map_or(bytes.len(), |n| i + n + 2);
            Kind::Other
        } else if b.is_ascii_digit() {
            i = number(bytes, i);
            Kind::Number
        } else if b.is_ascii_alphabetic() || b == b'_' || b >= 0x80 {
            while i < bytes.len() && (bytes[i].is_ascii_alphanumeric() || bytes[i] == b'_' || bytes[i] >= 0x80) {
                i += 1;
            }

            match &text[start..i] {
                "true" => Kind::True,
                "false" => Kind::False,
                _ => Kind::Name,
            }
        } else {
            let operator = OPERATORS.iter().find(|o| text[i..].starts_with(**o)).copied().unwrap_or(&text[i..i + 1]);
            i += operator.len();
            // An operand before it makes an operator binary.
            let binary = tokens.last().is_some_and(|t| match t.kind {
                Kind::Number | Kind::True | Kind::False | Kind::Close => true,
                Kind::Name => !matches!(
                    &text[t.start..t.end],
                    "return" | "if" | "while" | "match" | "in" | "case" | "else" | "as" | "switch" | "for" | "range"
                ),
                Kind::Other => {
                    !OPERATORS.contains(&&text[t.start..t.end])
                        && !matches!(&text[t.start..t.end], "=" | ":" | "?" | "&" | "*" | "+" | "." | "#" | "|" | "@" | "~")
                }
                _ => false,
            });
            operator_kind(operator, binary)
        };
        tokens.push(Token { kind, start, end: i });
    }

    tokens
}

fn operator_kind(operator: &str, binary: bool) -> Kind {
    match operator {
        "(" | "[" => Kind::Open,
        ")" | "]" => Kind::Close,
        "{" | "}" | ";" | "," => Kind::Stop,
        "==" | "!=" => Kind::Equality,
        "!" => Kind::Not,
        "+=" | "-=" | "++" | "--" => Kind::Additive,
        "*=" => Kind::Multiply,
        "/=" => Kind::Divide,
        "%=" => Kind::Remainder,
        "&=" => Kind::BitAnd,
        "|=" => Kind::BitOr,
        "^=" => Kind::BitXor,
        "<<=" => Kind::ShiftLeft,
        ">>=" => Kind::ShiftRight,
        "-" if !binary => Kind::Negate,
        _ if !binary => Kind::Other,
        "+" | "-" => Kind::Additive,
        "*" => Kind::Multiply,
        "/" => Kind::Divide,
        "%" => Kind::Remainder,
        "&" => Kind::BitAnd,
        "|" => Kind::BitOr,
        "^" => Kind::BitXor,
        "<<" => Kind::ShiftLeft,
        ">>" => Kind::ShiftRight,
        "<" | "<=" | ">" | ">=" => Kind::Relational,
        _ => Kind::Other,
    }
}

/// The end of a Rust raw string (`r"..."`, `r#"..."#`, with or without a `b`) that starts at `i`.
fn raw_string(text: &str, i: usize) -> Option<usize> {
    let rest = &text[i..];
    let after = rest.strip_prefix("br").or_else(|| rest.strip_prefix('r'))?;
    let hashes = after.bytes().take_while(|b| *b == b'#').count();
    let body = after[hashes..].strip_prefix('"')?;
    let close = format!("\"{}", "#".repeat(hashes));
    let start = text.len() - body.len();
    Some(body.find(&close).map_or(text.len(), |n| start + n + close.len()))
}

fn quoted(bytes: &[u8], mut i: usize, quote: u8) -> usize {
    i += 1;
    while i < bytes.len() && bytes[i] != quote {
        i += if bytes[i] == b'\\' { 2 } else { 1 };
    }

    (i + 1).min(bytes.len())
}

/// The end of a character literal, or of a Rust lifetime, that starts at `i`.
fn character(text: &str, i: usize) -> usize {
    let mut chars = text[i + 1..].char_indices();
    match chars.next() {
        Some((_, '\\')) => quoted(text.as_bytes(), i, b'\''),
        Some(_) => match chars.next() {
            Some((n, '\'')) => i + 1 + n + 1,
            _ => i + 1,
        },
        None => text.len(),
    }
}

fn number(bytes: &[u8], mut i: usize) -> usize {
    let start = i;
    while i < bytes.len() {
        let b = bytes[i];
        let digit_follows = bytes.get(i + 1).is_some_and(u8::is_ascii_digit);
        let exponent = matches!(bytes[i.saturating_sub(1)], b'e' | b'E') && !bytes[start..].starts_with(b"0x") && i > start;
        if b.is_ascii_alphanumeric()
            || b == b'_'
            || (b == b'.' && digit_follows)
            || (b == b'\'' && digit_follows)
            || (matches!(b, b'+' | b'-') && exponent && digit_follows)
        {
            i += 1;
        } else if b == b'.' && bytes.get(i + 1) != Some(&b'.') && !bytes.get(i + 1).is_some_and(|n| n.is_ascii_alphabetic() || *n == b'_') {
            return i + 1; // 1.
        } else {
            break;
        }
    }

    i
}

fn test_ranges(text: &str, tokens: &[Token]) -> Vec<(usize, usize)> {
    let mut ranges = Vec::new();
    let mut from = 0;
    while let Some(found) = text[from..].find("#[cfg(test)]") {
        let start = from + found;
        from = start + 1;
        let mut depth = 0;
        for token in &tokens[tokens.partition_point(|t| t.start < start + "#[cfg(test)]".len())..] {
            match &text[token.start..token.end] {
                "{" => depth += 1,
                "}" => depth -= 1,
                ";" if depth == 0 => break, // mod tests; in a file of its own
                _ => continue,
            }

            if depth == 0 {
                ranges.push((start, token.end));
                from = token.end;
                break;
            }
        }
    }

    ranges
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_condition_is_found_from_its_bracket_or_keyword() {
        let source = Source::new("int f(int a) {\n  if (a < 5 && g(a > 2)) return 1;\n}".to_string());
        let kinds = |column| source.condition(2, column).iter().map(|t| source.text_of(t).to_string()).collect::<Vec<_>>();
        assert_eq!(kinds(3), ["a", "<", "5", "&&", "g"]);
        assert_eq!(kinds(6), kinds(3));
        assert!(kinds(7).is_empty());
        assert!(source.condition(9, 1).is_empty());
    }

    fn kinds(text: &str) -> Vec<(Kind, String)> {
        let source = Source::new(text.to_string());
        source
            .tokens
            .iter()
            .filter(|t| !matches!(t.kind, Kind::Name | Kind::Other))
            .map(|t| (t.kind, source.text_of(t).to_string()))
            .collect()
    }

    #[test]
    fn operators_need_an_operand_before_them() {
        let is = |k, t: &str| (k, t.to_string());
        assert_eq!(kinds("a - -b"), [is(Kind::Additive, "-"), is(Kind::Negate, "-")]);
        assert_eq!(kinds("return -b"), [is(Kind::Negate, "-")]);
        assert_eq!(kinds("*a * &b & c"), [is(Kind::Multiply, "*"), is(Kind::BitAnd, "&")]);
        assert_eq!(kinds("fn f(a: &i32) -> i32"), [is(Kind::Open, "("), is(Kind::Close, ")")]);
    }

    #[test]
    fn text_in_strings_and_comments_is_skipped() {
        assert_eq!(kinds("\"a + b\" // c + d\n /* e + f */ r#\"g \" + h\"# 'x' '\\'' : &'a"), []);
    }

    #[test]
    fn an_expression_ends_at_its_bracket_or_separator() {
        let source = Source::new("let x = f(a + (b - c), d * e);\nlet y = 1;".to_string());
        let text = |line, column| source.expression(line, column).iter().map(|t| source.text_of(t).to_string()).collect::<Vec<_>>();
        assert_eq!(text(1, 11), ["a", "+"]);
        assert_eq!(text(1, 16), ["b", "-", "c"]);
        assert_eq!(text(1, 24), ["d", "*", "e"]);
        assert_eq!(text(2, 0), ["let", "y", "=", "1", ";"]);
        assert!(text(9, 1).is_empty());
    }

    #[test]
    fn numbers_are_read_with_separators_and_suffixes() {
        assert_eq!(integer("1_000u64"), Some(1000));
        assert_eq!(integer("0xFF"), Some(255));
        assert_eq!(integer("10UL"), Some(10));
        assert_eq!(integer("1.5"), None);
        assert_eq!(float("1.5f32"), Some(1.5));
        assert_eq!(float("2e-3"), Some(0.002));
        let source = Source::new("0..10 1.5e+3 2.max(1)".to_string());
        assert_eq!(
            source.tokens.iter().filter(|t| t.kind == Kind::Number).map(|t| source.text_of(t)).collect::<Vec<_>>(),
            ["0", "10", "1.5e+3", "2", "1"]
        );
    }

    #[test]
    fn rust_test_modules_are_found() {
        let text = "fn a() {}\n#[cfg(test)]\nmod tests { fn b() { } }\nfn c() {}";
        let source = Source::new(text.to_string());
        assert!(!source.is_test(text.find("fn a").unwrap()));
        assert!(source.is_test(text.find("fn b").unwrap()));
        assert!(!source.is_test(text.find("fn c").unwrap()));
    }

    #[test]
    fn positions_count_utf16_units() {
        let source = Source::new("é\n😀 + 1".to_string());
        let plus = source.text.find('+').unwrap();
        assert_eq!(source.position(plus), (2, 4));
        assert_eq!(source.utf16_offset(plus), 5);
    }

    #[test]
    fn a_call_ends_at_its_closing_bracket() {
        let source = Source::new("save(a, (b)); x".to_string());
        assert_eq!(source.call_end(&source.tokens[0]), Some("save(a, (b))".len()));
        assert_eq!(source.call_end(source.tokens.last().unwrap()), None);
    }
}
