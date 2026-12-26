//! The mutators for Rust code: ids, what they replace, and the catalog `list-mutators` prints.

/// A binary operator, its replacements and the mutator id of each.
pub struct OperatorSwap {
    pub from: &'static str,
    pub to: &'static [(&'static str, &'static str)],
}

/// Binary operators. Arithmetic and comparison swaps cover what cargo-mutants generates, plus the
/// boundary swaps `<=` to `<` and `>=` to `>` that Stryker makes.
pub const BINARY: &[OperatorSwap] = &[
    OperatorSwap { from: "+", to: &[("-", "arith.plus-to-minus"), ("*", "arith.plus-to-mul")] },
    OperatorSwap { from: "-", to: &[("+", "arith.minus-to-plus"), ("/", "arith.minus-to-div")] },
    OperatorSwap { from: "*", to: &[("+", "arith.mul-to-plus"), ("/", "arith.mul-to-div")] },
    OperatorSwap { from: "/", to: &[("%", "arith.div-to-mod"), ("*", "arith.div-to-mul")] },
    OperatorSwap { from: "%", to: &[("/", "arith.mod-to-div"), ("+", "arith.mod-to-plus")] },
    OperatorSwap { from: "<", to: &[("<=", "rel.lt-to-le"), (">", "rel.lt-to-gt"), ("==", "rel.lt-to-eq")] },
    OperatorSwap { from: "<=", to: &[("<", "rel.le-to-lt"), (">", "rel.le-to-gt")] },
    OperatorSwap { from: ">", to: &[(">=", "rel.gt-to-ge"), ("<", "rel.gt-to-lt"), ("==", "rel.gt-to-eq")] },
    OperatorSwap { from: ">=", to: &[(">", "rel.ge-to-gt"), ("<", "rel.ge-to-lt")] },
    OperatorSwap { from: "==", to: &[("!=", "eq.eq-to-ne")] },
    OperatorSwap { from: "!=", to: &[("==", "eq.ne-to-eq")] },
    OperatorSwap { from: "&&", to: &[("||", "logic.and-to-or")] },
    OperatorSwap { from: "||", to: &[("&&", "logic.or-to-and")] },
    OperatorSwap { from: "&", to: &[("|", "bit.and-to-or"), ("^", "bit.and-to-xor")] },
    OperatorSwap { from: "|", to: &[("&", "bit.or-to-and"), ("^", "bit.or-to-xor")] },
    OperatorSwap { from: "^", to: &[("&", "bit.xor-to-and"), ("|", "bit.xor-to-or")] },
    OperatorSwap { from: "<<", to: &[(">>", "bit.shl-to-shr")] },
    OperatorSwap { from: ">>", to: &[("<<", "bit.shr-to-shl")] },
    OperatorSwap { from: "+=", to: &[("-=", "assign.add-to-sub"), ("*=", "assign.add-to-mul")] },
    OperatorSwap { from: "-=", to: &[("+=", "assign.sub-to-add"), ("/=", "assign.sub-to-div")] },
    OperatorSwap { from: "*=", to: &[("+=", "assign.mul-to-add"), ("/=", "assign.mul-to-div")] },
    OperatorSwap { from: "/=", to: &[("%=", "assign.div-to-mod"), ("*=", "assign.div-to-mul")] },
    OperatorSwap { from: "%=", to: &[("/=", "assign.mod-to-div"), ("+=", "assign.mod-to-add")] },
    OperatorSwap { from: "&=", to: &[("|=", "assign.and-to-or"), ("^=", "assign.and-to-xor")] },
    OperatorSwap { from: "|=", to: &[("&=", "assign.or-to-and"), ("^=", "assign.or-to-xor")] },
    OperatorSwap { from: "^=", to: &[("&=", "assign.xor-to-and"), ("|=", "assign.xor-to-or")] },
    OperatorSwap { from: "<<=", to: &[(">>=", "assign.shl-to-shr")] },
    OperatorSwap { from: ">>=", to: &[("<<=", "assign.shr-to-shl")] },
];

pub const FN_VALUE: &str = "fn.body-to-value";
/// Yew's `Reducible` and Yewdux's `Reducer`.
pub const IGNORE_ACTION: &str = "store.reducer.ignore-action";
pub const NOT_REMOVAL: &str = "unary.not-removal";
pub const NEGATE_REMOVAL: &str = "unary.negate-removal";
pub const TRUE_TO_FALSE: &str = "bool.true-to-false";
pub const FALSE_TO_TRUE: &str = "bool.false-to-true";
pub const ARM_REMOVAL: &str = "match.arm-removal";
pub const GUARD_TO_TRUE: &str = "match.guard-to-true";
pub const GUARD_TO_FALSE: &str = "match.guard-to-false";

/// Every mutator id with a one-line description.
pub fn catalog() -> Vec<(&'static str, String)> {
    let mut all = vec![(FN_VALUE, "replace a function body with a value of its return type".to_string())];
    for swap in BINARY {
        for (to, id) in swap.to {
            all.push((id, format!("{} to {}", swap.from, to)));
        }
    }

    all.extend([
        (NOT_REMOVAL, "!x to x".to_string()),
        (NEGATE_REMOVAL, "-x to x".to_string()),
        (TRUE_TO_FALSE, "true to false".to_string()),
        (FALSE_TO_TRUE, "false to true".to_string()),
        (ARM_REMOVAL, "remove a match arm when a wildcard arm follows".to_string()),
        (GUARD_TO_TRUE, "match guard to true".to_string()),
        (GUARD_TO_FALSE, "match guard to false".to_string()),
        (IGNORE_ACTION, "a Yew or Yewdux reducer returns the state it was given".to_string()),
    ]);
    all.extend(
        crate::reactive::CATALOG
            .iter()
            .map(|(id, text)| (*id, text.to_string())),
    );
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

    #[test]
    fn group_patterns_match() {
        assert!(matches("arith.*", "arith.plus-to-minus"));
        assert!(!matches("arith.*", "assign.add-to-sub"));
        assert!(matches("rel.lt-to-le", "rel.lt-to-le"));
    }
}
