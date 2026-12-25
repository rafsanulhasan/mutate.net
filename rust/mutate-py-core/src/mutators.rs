//! The mutators: mutmut's set (arithmetic, comparison, boolean, keyword, number, string, call, lambda,
//! assignment, match and conditional-expression mutations) plus the boundary negations and `break` to
//! `continue` swap the other languages have.

/// Operator swaps of a binary operator: (operator, mutator id, replacement).
pub const BINARY: &[(&str, &str, &str)] = &[
    ("+", "arith.plus-to-minus", "-"),
    ("-", "arith.minus-to-plus", "+"),
    ("*", "arith.mul-to-div", "/"),
    ("/", "arith.div-to-mul", "*"),
    ("//", "arith.floordiv-to-div", "/"),
    ("%", "arith.mod-to-div", "/"),
    ("**", "arith.pow-to-mul", "*"),
    ("<<", "bit.shl-to-shr", ">>"),
    (">>", "bit.shr-to-shl", "<<"),
    ("&", "bit.and-to-or", "|"),
    ("|", "bit.or-to-and", "&"),
    ("^", "bit.xor-to-and", "&"),
    ("and", "logic.and-to-or", "or"),
    ("or", "logic.or-to-and", "and"),
];

/// Comparison operator swaps.
pub const COMPARISON: &[(&str, &str, &str)] = &[
    ("<", "rel.lt-to-le", "<="),
    ("<", "rel.lt-to-ge", ">="),
    ("<=", "rel.le-to-lt", "<"),
    ("<=", "rel.le-to-gt", ">"),
    (">", "rel.gt-to-ge", ">="),
    (">", "rel.gt-to-le", "<="),
    (">=", "rel.ge-to-gt", ">"),
    (">=", "rel.ge-to-lt", "<"),
    ("==", "eq.eq-to-ne", "!="),
    ("!=", "eq.ne-to-eq", "=="),
    ("is", "identity.is-to-is-not", "is not"),
    ("is not", "identity.is-not-to-is", "is"),
    ("in", "membership.in-to-not-in", "not in"),
    ("not in", "membership.not-in-to-in", "in"),
];

/// Augmented assignment operator swaps.
pub const AUGMENTED: &[(&str, &str, &str)] = &[
    ("+=", "assign.add-to-sub", "-="),
    ("-=", "assign.sub-to-add", "+="),
    ("*=", "assign.mul-to-div", "/="),
    ("/=", "assign.div-to-mul", "*="),
    ("//=", "assign.floordiv-to-div", "/="),
    ("%=", "assign.mod-to-div", "/="),
    ("**=", "assign.pow-to-mul", "*="),
    ("<<=", "assign.shl-to-shr", ">>="),
    (">>=", "assign.shr-to-shl", "<<="),
    ("&=", "assign.and-to-or", "|="),
    ("|=", "assign.or-to-and", "&="),
    ("^=", "assign.xor-to-and", "&="),
];

/// String method swaps: (method, mutator id, replacement).
pub const METHODS: &[(&str, &str, &str)] = &[
    ("lower", "method.lower-to-upper", "upper"),
    ("upper", "method.upper-to-lower", "lower"),
    ("lstrip", "method.lstrip-to-rstrip", "rstrip"),
    ("rstrip", "method.rstrip-to-lstrip", "lstrip"),
    ("find", "method.find-to-rfind", "rfind"),
    ("rfind", "method.rfind-to-find", "find"),
    ("ljust", "method.ljust-to-rjust", "rjust"),
    ("rjust", "method.rjust-to-ljust", "ljust"),
    ("index", "method.index-to-rindex", "rindex"),
    ("rindex", "method.rindex-to-index", "index"),
    (
        "removeprefix",
        "method.removeprefix-to-removesuffix",
        "removesuffix",
    ),
    (
        "removesuffix",
        "method.removesuffix-to-removeprefix",
        "removeprefix",
    ),
    ("partition", "method.partition-to-rpartition", "rpartition"),
    ("rpartition", "method.rpartition-to-partition", "partition"),
    ("split", "method.split-to-rsplit", "rsplit"),
    ("rsplit", "method.rsplit-to-split", "split"),
];

pub const MINUS_TO_PLUS: &str = "unary.minus-to-plus";
pub const PLUS_TO_MINUS: &str = "unary.plus-to-minus";
pub const NOT_REMOVAL: &str = "unary.not-removal";
pub const INVERT_REMOVAL: &str = "unary.invert-removal";
pub const TRUE_TO_FALSE: &str = "bool.true-to-false";
pub const FALSE_TO_TRUE: &str = "bool.false-to-true";
pub const DEEPCOPY: &str = "name.deepcopy-to-copy";
pub const NUMBER: &str = "number.increment";
pub const STRING_WRAP: &str = "string.wrap";
pub const STRING_LOWER: &str = "string.lower";
pub const STRING_UPPER: &str = "string.upper";
pub const ARG_TO_NONE: &str = "call.arg-to-none";
pub const ARG_REMOVAL: &str = "call.arg-removal";
pub const DICT_KEYWORD: &str = "call.dict-keyword";
pub const LAMBDA: &str = "lambda.body-to-none";
pub const VALUE_TO_NONE: &str = "assign.value-to-none";
pub const TO_PLAIN: &str = "assign.to-plain";
pub const BREAK_TO_RETURN: &str = "loop.break-to-return";
pub const BREAK_TO_CONTINUE: &str = "loop.break-to-continue";
pub const CONTINUE_TO_BREAK: &str = "loop.continue-to-break";
pub const CASE_REMOVAL: &str = "match.case-removal";
pub const TERNARY_FALSE: &str = "ternary.condition-to-false";
pub const TERNARY_TRUE: &str = "ternary.condition-to-true";

/// Every mutator with a description, sorted by id.
pub fn catalog() -> Vec<(&'static str, String)> {
    let mut all: Vec<(&'static str, String)> = Vec::new();
    for table in [BINARY, COMPARISON, AUGMENTED] {
        all.extend(
            table
                .iter()
                .map(|(from, id, to)| (*id, format!("{from} to {to}"))),
        );
    }

    all.extend(
        METHODS
            .iter()
            .map(|(from, id, to)| (*id, format!(".{from}() to .{to}()"))),
    );
    all.extend([
        (MINUS_TO_PLUS, "-x to +x".to_string()),
        (PLUS_TO_MINUS, "+x to -x".to_string()),
        (NOT_REMOVAL, "not x to x".to_string()),
        (INVERT_REMOVAL, "~x to x".to_string()),
        (TRUE_TO_FALSE, "True to False".to_string()),
        (FALSE_TO_TRUE, "False to True".to_string()),
        (DEEPCOPY, "deepcopy to copy".to_string()),
        (NUMBER, "a number to that number plus one".to_string()),
        (STRING_WRAP, "\"s\" to \"XXsXX\"".to_string()),
        (STRING_LOWER, "a string literal to lower case".to_string()),
        (STRING_UPPER, "a string literal to upper case".to_string()),
        (ARG_TO_NONE, "a call argument to None".to_string()),
        (ARG_REMOVAL, "remove a call argument".to_string()),
        (DICT_KEYWORD, "dict(a=b) to dict(aXX=b)".to_string()),
        (LAMBDA, "lambda: x to lambda: None".to_string()),
        (
            VALUE_TO_NONE,
            "a = b to a = None (a = None to a = \"\")".to_string(),
        ),
        (
            TO_PLAIN,
            "a += b to a = b (any augmented assignment)".to_string(),
        ),
        (BREAK_TO_RETURN, "break to return".to_string()),
        (BREAK_TO_CONTINUE, "break to continue".to_string()),
        (CONTINUE_TO_BREAK, "continue to break".to_string()),
        (CASE_REMOVAL, "remove a case of a match".to_string()),
        (
            TERNARY_FALSE,
            "a if c else b to a if (c) and False else b".to_string(),
        ),
        (
            TERNARY_TRUE,
            "a if c else b to a if (c) or True else b".to_string(),
        ),
    ]);
    all.extend(crate::reactive::catalog());
    all.sort_by_key(|(id, _)| *id);
    all
}

/// True when `pattern` (an id, or a `group.*` prefix) names mutator `id`.
pub fn matches(pattern: &str, id: &str) -> bool {
    match pattern.strip_suffix(".*") {
        Some(group) => id.split('.').next() == Some(group),
        None => pattern == id,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ids_are_unique() {
        let ids: Vec<&str> = catalog().iter().map(|(id, _)| *id).collect();
        let unique: std::collections::HashSet<&&str> = ids.iter().collect();
        assert_eq!(ids.len(), unique.len());
    }
}
