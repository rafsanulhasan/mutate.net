//! Mutations of a JavaScript regular expression pattern: anchors, quantifiers, character classes, shorthands (`\d`),
//! Unicode properties, capture groups and lookarounds, the same set as the C# regex mutators. Each one is a text edit
//! of the pattern, so everything it does not touch stays as written; a result that is not a valid regular expression
//! with the same flags is dropped.
//!
//! The Babel engine has the same algorithm in js/src/regex.mjs: keep the two in step, as both engines must find the
//! same mutants. The pattern is walked by code point in both.

use oxc_allocator::Allocator;
use oxc_regular_expression::{LiteralParser, Options};

/// Every regex mutator id with its description, in catalog order.
pub const CATALOG: &[(&str, &str)] = &[
    ("regex.anchor-removal", "remove an anchor (^, $, \\b, \\B)"),
    ("regex.quantifier-removal", "remove a quantifier (a+ to a)"),
    ("regex.quantifier-to-lazy", "greedy quantifier to lazy (a+ to a+?)"),
    ("regex.quantifier-quantity", "change a quantifier's bounds (a{1,3} to a{2,3}, a+ to a{2,})"),
    ("regex.class-negation", "[abc] to [^abc] and back"),
    ("regex.class-child-removal", "remove one member of a character class ([abc] to [bc])"),
    ("regex.class-to-any", "[abc] to [\\w\\W]"),
    ("regex.class-range", "narrow or widen a range ([a-z] to [b-z])"),
    ("regex.shorthand-negation", "\\d to \\D, \\w to \\W, \\s to \\S and back"),
    ("regex.shorthand-to-any", "\\d to [\\d\\D]"),
    ("regex.shorthand-nullification", "\\d to d"),
    ("regex.unicode-negation", "\\p{L} to \\P{L} and back (u and v flags)"),
    ("regex.group-to-noncapturing", "(a) to (?:a)"),
    ("regex.lookaround-negation", "(?=a) to (?!a), (?<=a) to (?<!a) and back"),
];

/// One mutated pattern.
#[derive(Debug, PartialEq, Eq)]
pub struct PatternMutation {
    pub id: &'static str,
    pub pattern: String,
}

struct PatternEdit {
    start: usize,
    length: usize,
    text: String,
    id: &'static str,
}

fn parses(allocator: &Allocator, pattern: &str, flags: &str) -> bool {
    LiteralParser::new(allocator, pattern, Some(flags), Options::default()).parse().is_ok()
}

/// Every mutation of `pattern` that is still a valid regular expression with `flags`, in pattern order. `literal` is
/// true for the body of a /regex/ literal, which cannot be empty or start with `*`. Patterns the parser does not
/// follow (modifiers, v-flag set operations, duplicate group names) give none.
pub fn mutate_pattern(pattern: &str, flags: &str, literal: bool) -> Vec<PatternMutation> {
    let mut result = Vec::new();
    let allocator = Allocator::default();
    if pattern.is_empty() || !parses(&allocator, pattern, flags) {
        return result;
    }

    let chars: Vec<char> = pattern.chars().collect();
    let unicode = flags.contains('u') || flags.contains('v');
    let Some(edits) = Parser::new(&chars, unicode, flags.contains('v')).parse() else { return result };
    let mut seen = std::collections::HashSet::new();
    seen.insert(pattern.to_string());
    for edit in edits {
        let mut mutated: String = chars[..edit.start].iter().collect();
        mutated.push_str(&edit.text);
        mutated.extend(&chars[edit.start + edit.length..]);
        if literal && (mutated.is_empty() || mutated.starts_with('*')) {
            continue;
        }

        if seen.insert(mutated.clone()) && parses(&allocator, &mutated, flags) {
            result.push(PatternMutation { id: edit.id, pattern: mutated });
        }
    }

    result
}

/// The source text of a string literal holding `value`, quoted with `quote` (' or ").
pub fn quote_string(value: &str, quote: char) -> String {
    let mut out = String::new();
    out.push(quote);
    for c in value.chars() {
        match c {
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            '\u{2028}' | '\u{2029}' => out.push_str(&format!("\\u{:X}", c as u32)),
            c if c == quote => {
                out.push('\\');
                out.push(c);
            }
            c if (c as u32) < 0x20 || c as u32 == 0x7f => out.push_str(&format!("\\x{:02X}", c as u32)),
            c => out.push(c),
        }
    }

    out.push(quote);
    out
}

struct Unsupported;

type Parsed<T> = Result<T, Unsupported>;

/// A single pass over the pattern that records edits as it recognizes each construct.
struct Parser<'c> {
    cs: &'c [char],
    unicode: bool,
    sets: bool,
    pos: usize,
    edits: Vec<PatternEdit>,
    names: std::collections::HashSet<String>,
}

fn is_hex(c: Option<char>) -> bool {
    c.is_some_and(|c| c.is_ascii_hexdigit())
}

fn is_digit(c: Option<char>) -> bool {
    c.is_some_and(|c| c.is_ascii_digit())
}

fn is_ascii_alphanumeric(cp: i64) -> bool {
    (0x30..=0x39).contains(&cp) || (0x41..=0x5a).contains(&cp) || (0x61..=0x7a).contains(&cp)
}

impl<'c> Parser<'c> {
    fn new(cs: &'c [char], unicode: bool, sets: bool) -> Self {
        Self { cs, unicode, sets, pos: 0, edits: Vec::new(), names: std::collections::HashSet::new() }
    }

    fn parse(mut self) -> Option<Vec<PatternEdit>> {
        match self.sequence(true) {
            Ok(()) if self.pos == self.cs.len() => Some(self.edits),
            _ => None,
        }
    }

    fn get(&self, at: usize) -> Option<char> {
        self.cs.get(at).copied()
    }

    fn current(&self) -> Option<char> {
        self.get(self.pos)
    }

    fn at(&self, text: &str) -> bool {
        text.chars().enumerate().all(|(i, c)| self.get(self.pos + i) == Some(c))
    }

    fn slice(&self, start: usize, end: usize) -> String {
        self.cs[start..end].iter().collect()
    }

    fn index_of(&self, c: char, from: usize) -> Option<usize> {
        (from..self.cs.len()).find(|&i| self.cs[i] == c)
    }

    fn add(&mut self, start: usize, length: usize, text: impl Into<String>, id: &'static str) {
        self.edits.push(PatternEdit { start, length, text: text.into(), id });
    }

    fn sequence(&mut self, top_level: bool) -> Parsed<()> {
        while let Some(c) = self.current() {
            match c {
                ')' if top_level => return Err(Unsupported),
                ')' => return Ok(()),
                '|' => self.pos += 1,
                '^' | '$' => {
                    self.add(self.pos, 1, "", "regex.anchor-removal");
                    self.pos += 1;
                }
                _ => {
                    // An anchor has nothing to quantify.
                    if self.atom()? {
                        self.quantifier();
                    }
                }
            }
        }

        Ok(())
    }

    /// Parses one atom; false when it cannot take a quantifier.
    fn atom(&mut self) -> Parsed<bool> {
        match self.current() {
            Some('\\') => self.escape(false),
            Some('[') => self.character_class().map(|()| true),
            Some('(') => self.group().map(|()| true),
            _ => {
                self.pos += 1;
                Ok(true)
            }
        }
    }

    fn group(&mut self) -> Parsed<()> {
        let start = self.pos;
        self.pos += 1; // (
        if self.current() == Some('?') {
            self.pos += 1;
            let Some(c) = self.current() else { return Err(Unsupported) };
            if c == '=' || c == '!' {
                self.add(self.pos, 1, if c == '=' { "!" } else { "=" }, "regex.lookaround-negation");
                self.pos += 1;
            } else if self.at("<=") || self.at("<!") {
                let text = if self.get(self.pos + 1) == Some('=') { "!" } else { "=" };
                self.add(self.pos + 1, 1, text, "regex.lookaround-negation");
                self.pos += 2;
            } else if c == '<' {
                // A named group: its name is how the code reads it, so it stays.
                let end = self.index_of('>', self.pos + 1).ok_or(Unsupported)?;
                let name = self.slice(self.pos + 1, end);
                if !self.names.insert(name) {
                    return Err(Unsupported);
                }

                self.pos = end + 1;
            } else if c == ':' {
                self.pos += 1;
            } else {
                return Err(Unsupported); // modifiers, (?i:...)
            }
        } else {
            self.add(start, 1, "(?:", "regex.group-to-noncapturing");
        }

        self.sequence(false)?;
        if self.pos >= self.cs.len() {
            return Err(Unsupported);
        }

        self.pos += 1; // )
        Ok(())
    }

    /// Parses an escape; false for the anchors \b and \B.
    fn escape(&mut self, in_class: bool) -> Parsed<bool> {
        let start = self.pos;
        self.pos += 1;
        let Some(c) = self.current() else { return Err(Unsupported) };
        self.pos += 1;
        match c {
            'b' | 'B' => {
                if in_class {
                    return Ok(true);
                }

                self.add(start, 2, "", "regex.anchor-removal");
                Ok(false)
            }
            'd' | 'D' | 'w' | 'W' | 's' | 'S' => {
                let flipped = if c.is_ascii_lowercase() { c.to_ascii_uppercase() } else { c.to_ascii_lowercase() };
                self.add(start, 2, format!("\\{flipped}"), "regex.shorthand-negation");
                self.add(start, 2, c.to_string(), "regex.shorthand-nullification");
                if !in_class {
                    self.add(start, 2, format!("[\\{c}\\{flipped}]"), "regex.shorthand-to-any");
                }

                Ok(true)
            }
            'p' | 'P' => {
                if !self.unicode {
                    return Ok(true); // without u or v, \p is the letter p
                }

                let end = if self.current() == Some('{') { self.index_of('}', self.pos) } else { None };
                let end = end.ok_or(Unsupported)?;
                self.pos = end + 1;
                let negated = format!("{}{}", if c == 'p' { "\\P" } else { "\\p" }, self.slice(start + 2, end + 1));
                self.add(start, end + 1 - start, negated, "regex.unicode-negation");
                Ok(true)
            }
            'k' => {
                if self.current() == Some('<') {
                    let end = self.index_of('>', self.pos + 1).ok_or(Unsupported)?;
                    self.pos = end + 1;
                }

                Ok(true)
            }
            'x' => {
                if is_hex(self.current()) && is_hex(self.get(self.pos + 1)) {
                    self.pos += 2;
                }

                Ok(true)
            }
            'u' => {
                if self.unicode && self.current() == Some('{') {
                    let end = self.index_of('}', self.pos).ok_or(Unsupported)?;
                    self.pos = end + 1;
                } else if (0..4).all(|i| is_hex(self.get(self.pos + i))) {
                    self.pos += 4;
                }

                Ok(true)
            }
            'c' => {
                if self.current().is_some_and(|c| c.is_ascii_alphabetic()) {
                    self.pos += 1;
                }

                Ok(true)
            }
            c if c.is_ascii_digit() => {
                while is_digit(self.current()) {
                    self.pos += 1;
                }

                Ok(true)
            }
            _ => Ok(true),
        }
    }

    fn character_class(&mut self) -> Parsed<()> {
        let start = self.pos;
        self.pos += 1; // [
        let negated = self.current() == Some('^');
        if negated {
            self.pos += 1;
        }

        let mut children = Vec::new();
        loop {
            let Some(c) = self.current() else { return Err(Unsupported) };
            if c == ']' {
                break;
            }

            // v-flag nested classes, set operations and string literals are not followed.
            if self.sets && (c == '[' || self.at("&&") || self.at("--") || self.at("\\q")) {
                return Err(Unsupported);
            }

            let item_start = self.pos;
            let low = self.class_character()?;
            if let Some(low) = low
                && self.pos + 1 < self.cs.len()
                && self.current() == Some('-')
                && self.get(self.pos + 1) != Some(']')
            {
                if self.sets && self.get(self.pos + 1) == Some('-') {
                    return Err(Unsupported);
                }

                let high_start = self.pos + 1;
                self.pos += 1;
                if let Some(high) = self.class_character()? {
                    self.range_edits(item_start, low, high_start, high);
                }
            }

            children.push((item_start, self.pos - item_start));
        }

        self.pos += 1; // ]
        let text = self.slice(start, self.pos);
        self.add(start + 1, usize::from(negated), if negated { "" } else { "^" }, "regex.class-negation");
        if children.len() > 1 {
            for (child_start, child_length) in children {
                self.add(child_start, child_length, "", "regex.class-child-removal");
            }
        }

        if text != "[\\w\\W]" && text != "[\\W\\w]" {
            self.add(start, self.pos - start, "[\\w\\W]", "regex.class-to-any");
        }

        Ok(())
    }

    /// Parses one class member; its code point when it is a single literal character.
    fn class_character(&mut self) -> Parsed<Option<i64>> {
        let c = self.current().ok_or(Unsupported)?;
        if c != '\\' {
            self.pos += 1;
            return Ok(Some(i64::from(u32::from(c))));
        }

        // Escapes (\d, \-, \x41, ...) are kept out of range edits, which change one character of text.
        self.escape(true)?;
        Ok(None)
    }

    /// a-z to b-z, a-y, ...: each end moves by one, to an ASCII letter or digit, as long as the range stays valid.
    fn range_edits(&mut self, low_start: usize, low: i64, high_start: usize, high: i64) {
        let text = |cp: i64| char::from_u32(cp as u32).map(String::from).unwrap_or_default();
        for offset in [-1, 1] {
            let new_low = low + offset;
            if new_low <= high && is_ascii_alphanumeric(new_low) {
                self.add(low_start, 1, text(new_low), "regex.class-range");
            }

            let new_high = high + offset;
            if low <= new_high && is_ascii_alphanumeric(new_high) {
                self.add(high_start, 1, text(new_high), "regex.class-range");
            }
        }
    }

    /// Reads ASCII digits; their value, or None when there are none or too many to change safely.
    fn number(&mut self) -> Option<i64> {
        let start = self.pos;
        while is_digit(self.current()) {
            self.pos += 1;
        }

        if self.pos == start || self.pos - start > 9 { None } else { self.slice(start, self.pos).parse().ok() }
    }

    /// The bounds of a {n}, {n,} or {n,m} quantifier (max None when open), and whether it has a comma; None when the
    /// brace is a literal.
    fn braces(&mut self) -> Option<(i64, Option<i64>, bool)> {
        let saved = self.pos;
        self.pos += 1; // {
        let result = (|| {
            let min = self.number()?;
            let mut max = Some(min);
            let mut comma = false;
            if self.current() == Some(',') {
                comma = true;
                self.pos += 1;
                max = if is_digit(self.current()) { Some(self.number()?) } else { None };
            }

            (self.current() == Some('}')).then_some((min, max, comma))
        })();
        match result {
            Some(bounds) => {
                self.pos += 1; // }
                Some(bounds)
            }
            None => {
                self.pos = saved;
                None
            }
        }
    }

    fn quantifier(&mut self) {
        let start = self.pos;
        let (min, max, bounded, comma) = match self.current() {
            Some('*') => (0, None, false, false),
            Some('+') => (1, None, false, false),
            Some('?') => (0, Some(1), false, false),
            Some('{') => match self.braces() {
                Some((min, max, comma)) => (min, max, true, comma),
                None => return, // a literal '{'
            },
            _ => return,
        };
        if !bounded {
            self.pos += 1;
        }

        let quantifier_length = self.pos - start;
        let lazy = self.current() == Some('?');
        if lazy {
            self.pos += 1;
        }

        self.add(start, self.pos - start, "", "regex.quantifier-removal");
        if !lazy {
            self.add(self.pos, 0, "?", "regex.quantifier-to-lazy");
        }

        // {n} has one count: its neighbours would change what it means, not its bounds.
        if bounded && !comma {
            return;
        }

        let mut variants = Vec::new();
        match max {
            None => {
                if min > 0 {
                    variants.push((min - 1, None));
                }

                variants.push((min + 1, None));
            }
            Some(max) => {
                for (l, h) in [(min - 1, max), (min + 1, max), (min, max - 1), (min, max + 1)] {
                    if l >= 0 && h >= 0 && l <= h {
                        variants.push((l, Some(h)));
                    }
                }
            }
        }

        for (l, h) in variants {
            let text = match h {
                None => format!("{{{l},}}"),
                Some(h) => format!("{{{l},{h}}}"),
            };
            self.add(start, quantifier_length, text, "regex.quantifier-quantity");
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn mutate(pattern: &str, flags: &str) -> Vec<String> {
        mutate_pattern(pattern, flags, true).into_iter().map(|m| format!("{}:{}", m.id, m.pattern)).collect()
    }

    #[test]
    fn anchors_and_quantifiers_are_mutated() {
        assert_eq!(
            mutate("^ab+c$", ""),
            [
                "regex.anchor-removal:ab+c$",
                "regex.quantifier-removal:^abc$",
                "regex.quantifier-to-lazy:^ab+?c$",
                "regex.quantifier-quantity:^ab{0,}c$",
                "regex.quantifier-quantity:^ab{2,}c$",
                "regex.anchor-removal:^ab+c",
            ]
        );
    }

    #[test]
    fn unicode_properties_need_the_u_or_v_flag() {
        assert!(mutate("\\p{L}", "u").contains(&"regex.unicode-negation:\\P{L}".to_string()));
        assert!(mutate("\\p{L}", "").is_empty());
    }

    #[test]
    fn literals_that_would_not_be_a_regex_are_dropped() {
        // `//` would be a comment and `*` cannot start a literal.
        assert!(mutate("^", "").is_empty());
        assert!(mutate_pattern("^", "", false).iter().any(|m| m.pattern.is_empty()));
    }

    #[test]
    fn patterns_the_parser_does_not_follow_are_left_alone() {
        assert!(mutate("(?i:a)", "").is_empty());
        assert!(mutate("[[a-z]--[aeiou]]", "v").is_empty());
    }

    #[test]
    fn strings_are_quoted_like_the_babel_engine() {
        assert_eq!(quote_string("a\\d'\n", '\''), "'a\\\\d\\'\\n'");
    }
}
