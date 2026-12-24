//! The mutators for WebAssembly code. Each one is named after the operator in the source that it changes, since that
//! is what the report shows; `analyze` maps the operator to the instructions it was compiled to.

/// Every mutator id with a one-line description.
pub const CATALOG: &[(&str, &str)] = &[
    ("wasm.arith.add-to-sub", "a + compiled to an add or sub instruction: the other one"),
    ("wasm.arith.sub-to-add", "a - compiled to an add or sub instruction: the other one"),
    ("wasm.arith.mul-to-div", "mul to div"),
    ("wasm.arith.div-to-mul", "div to mul"),
    ("wasm.arith.rem-to-mul", "rem to mul"),
    ("wasm.bitwise.and-to-or", "and to or"),
    ("wasm.bitwise.or-to-and", "or to and"),
    ("wasm.bitwise.xor-to-and", "xor to and"),
    ("wasm.bitwise.shl-to-shr", "shl to shr"),
    ("wasm.bitwise.shr-to-shl", "shr to shl"),
    ("wasm.compare.eq-to-ne", "== to !="),
    ("wasm.compare.ne-to-eq", "!= to =="),
    ("wasm.compare.lt-to-le", "< to <= (the comparison's boundary)"),
    ("wasm.compare.lt-to-ge", "< to >= (the comparison negated)"),
    ("wasm.compare.le-to-lt", "<= to < (the comparison's boundary)"),
    ("wasm.compare.le-to-gt", "<= to > (the comparison negated)"),
    ("wasm.compare.gt-to-ge", "> to >= (the comparison's boundary)"),
    ("wasm.compare.gt-to-le", "> to <= (the comparison negated)"),
    ("wasm.compare.ge-to-gt", ">= to > (the comparison's boundary)"),
    ("wasm.compare.ge-to-lt", ">= to < (the comparison negated)"),
    ("wasm.unary.negate-removal", "-x to x, for floating-point numbers"),
    ("wasm.unary.not-removal", "!x to x"),
    ("wasm.boolean.true-to-false", "true to false"),
    ("wasm.boolean.false-to-true", "false to true"),
    ("wasm.number.increment", "a number constant n to n + 1"),
    ("wasm.call.remove-void", "remove a call of a function in the project that returns nothing"),
];

/// True when `pattern` (an id, or a `group.*` prefix such as `wasm.*` or `wasm.arith.*`) names mutator `id`.
pub fn matches(pattern: &str, id: &str) -> bool {
    match pattern.strip_suffix('*') {
        Some(prefix) if prefix.ends_with('.') => id.starts_with(prefix),
        _ => pattern == id,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ids_are_unique() {
        let unique: std::collections::HashSet<_> = CATALOG.iter().map(|(id, _)| id).collect();
        assert_eq!(CATALOG.len(), unique.len());
    }

    #[test]
    fn patterns_name_an_id_or_a_group() {
        assert!(matches("wasm.*", "wasm.arith.add-to-sub"));
        assert!(matches("wasm.arith.*", "wasm.arith.add-to-sub"));
        assert!(!matches("wasm.arith.*", "wasm.bitwise.and-to-or"));
        assert!(matches("wasm.arith.add-to-sub", "wasm.arith.add-to-sub"));
        assert!(!matches("wasm.arith", "wasm.arith.add-to-sub"));
    }
}
