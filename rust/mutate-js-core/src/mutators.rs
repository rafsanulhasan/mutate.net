//! The JavaScript/TypeScript mutator catalog. Ids and descriptions match the Babel engine (js/src/mutators.mjs),
//! so configs, suppressions and reports work the same with either engine.

/// Binary operator swaps: operator, then (id, replacement) pairs.
pub const BINARY: &[(&str, &[(&str, &str)])] = &[
    ("+", &[("arith.plus-to-minus", "-")]),
    ("-", &[("arith.minus-to-plus", "+")]),
    ("*", &[("arith.mul-to-div", "/")]),
    ("/", &[("arith.div-to-mul", "*")]),
    ("%", &[("arith.mod-to-mul", "*")]),
    ("<", &[("rel.lt-to-le", "<="), ("rel.lt-to-ge", ">=")]),
    ("<=", &[("rel.le-to-lt", "<"), ("rel.le-to-gt", ">")]),
    (">", &[("rel.gt-to-ge", ">="), ("rel.gt-to-le", "<=")]),
    (">=", &[("rel.ge-to-gt", ">"), ("rel.ge-to-lt", "<")]),
    ("===", &[("eq.strict-eq-to-ne", "!==")]),
    ("!==", &[("eq.strict-ne-to-eq", "===")]),
    ("==", &[("eq.eq-to-ne", "!=")]),
    ("!=", &[("eq.ne-to-eq", "==")]),
    ("&", &[("bit.and-to-or", "|")]),
    ("|", &[("bit.or-to-and", "&")]),
    ("^", &[("bit.xor-to-and", "&")]),
    ("<<", &[("bit.shl-to-shr", ">>")]),
    (">>", &[("bit.shr-to-shl", "<<")]),
];

pub const LOGICAL: &[(&str, &[(&str, &str)])] =
    &[("&&", &[("logic.and-to-or", "||")]), ("||", &[("logic.or-to-and", "&&")]), ("??", &[("logic.coalesce-to-and", "&&")])];

pub const ASSIGNMENT: &[(&str, &[(&str, &str)])] = &[
    ("+=", &[("assign.add-to-sub", "-=")]),
    ("-=", &[("assign.sub-to-add", "+=")]),
    ("*=", &[("assign.mul-to-div", "/=")]),
    ("/=", &[("assign.div-to-mul", "*=")]),
    ("%=", &[("assign.mod-to-mul", "*=")]),
    ("&&=", &[("assign.and-to-or", "||=")]),
    ("||=", &[("assign.or-to-and", "&&=")]),
    ("??=", &[("assign.coalesce-to-and", "&&=")]),
];

pub const METHOD_SWAPS: &[(&str, &str)] = &[
    ("some", "every"),
    ("every", "some"),
    ("startsWith", "endsWith"),
    ("endsWith", "startsWith"),
    ("toUpperCase", "toLowerCase"),
    ("toLowerCase", "toUpperCase"),
    ("toLocaleUpperCase", "toLocaleLowerCase"),
    ("toLocaleLowerCase", "toLocaleUpperCase"),
    ("trimStart", "trimEnd"),
    ("trimEnd", "trimStart"),
    ("min", "max"),
    ("max", "min"),
    ("indexOf", "lastIndexOf"),
    ("lastIndexOf", "indexOf"),
    ("find", "findLast"),
    ("findLast", "find"),
    ("findIndex", "findLastIndex"),
    ("findLastIndex", "findIndex"),
];

pub fn lookup(
    table: &'static [(&'static str, &'static [(&'static str, &'static str)])],
    op: &str,
) -> &'static [(&'static str, &'static str)] {
    table.iter().find(|(o, _)| *o == op).map(|(_, list)| *list).unwrap_or(&[])
}

pub fn method_swap(name: &str) -> Option<&'static str> {
    METHOD_SWAPS.iter().find(|(from, _)| *from == name).map(|(_, to)| *to)
}

/// Every mutator id with its description, for `list-mutators`.
pub fn catalog() -> Vec<(String, String)> {
    let mut out = Vec::new();
    for table in [BINARY, LOGICAL, ASSIGNMENT] {
        for (op, list) in table {
            for (id, to) in *list {
                out.push((id.to_string(), format!("{op} to {to}")));
            }
        }
    }

    for (id, description) in [
        ("unary.not-removal", "!x to x"),
        ("unary.negate-removal", "-x to x"),
        ("unary.bitwise-not-removal", "~x to x"),
        ("update.inc-to-dec", "++ to --"),
        ("update.dec-to-inc", "-- to ++"),
        ("bool.true-to-false", "true to false"),
        ("bool.false-to-true", "false to true"),
        ("cond.to-true", "condition to true"),
        ("cond.to-false", "condition to false"),
        ("string.to-empty", "\"text\" to \"\""),
        ("string.empty-to-text", "\"\" to \"mutate.net\""),
        ("string.template-to-empty", "`text` to ``"),
        ("unary.plus-to-minus", "+x to -x"),
        ("array.to-empty", "[a, b] to []"),
        ("array.empty-to-filled", "[] to [\"mutate.net\"]"),
        ("object.to-empty", "{ a: 1 } to {}"),
        ("optional.removal", "a?.b to a.b"),
        ("arrow.to-undefined", "() => x to () => undefined"),
        ("method.swap", "some/every, startsWith/endsWith, min/max, ... swapped"),
        ("method.filter-removal", "xs.filter(f) to xs"),
        ("method.removal", "xs.sort(), s.trim(), xs.slice(1), ... to the receiver"),
        ("statement.call-removal", "remove a call statement"),
        ("statement.expression-removal", "remove an assignment or increment statement"),
        ("statement.jump-removal", "remove return;, throw, break or continue"),
        ("block.removal", "empty a function, if, else, loop or try body"),
    ] {
        out.push((id.to_string(), description.to_string()));
    }

    for (id, description) in crate::regex::CATALOG.iter().chain(crate::store::CATALOG) {
        out.push((id.to_string(), description.to_string()));
    }

    for (id, description) in crate::rxjs::catalog() {
        out.push((id.to_string(), description.to_string()));
    }

    out
}

/// True when `pattern` (an id, `group.*` or `*`) names `id`.
pub fn matches(pattern: &str, id: &str) -> bool {
    pattern == "*" || pattern == id || (pattern.ends_with(".*") && id.starts_with(&pattern[..pattern.len() - 1]))
}
