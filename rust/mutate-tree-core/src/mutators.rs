//! The mutators of Java, C, C++ and PHP: ids shared with mutate.net's other languages, and what each language
//! has on top.

use crate::language::Language;

/// (operator, replacement, mutator id)
pub type Swap = (&'static str, &'static str, &'static str);

/// Binary operators every one of the languages has.
const BINARY: &[Swap] = &[
    ("+", "-", "arith.plus-to-minus"),
    ("-", "+", "arith.minus-to-plus"),
    ("*", "/", "arith.mul-to-div"),
    ("/", "*", "arith.div-to-mul"),
    ("%", "*", "arith.mod-to-mul"),
    ("<", "<=", "rel.lt-to-le"),
    ("<", ">=", "rel.lt-to-ge"),
    ("<=", "<", "rel.le-to-lt"),
    ("<=", ">", "rel.le-to-gt"),
    (">", ">=", "rel.gt-to-ge"),
    (">", "<=", "rel.gt-to-le"),
    (">=", ">", "rel.ge-to-gt"),
    (">=", "<", "rel.ge-to-lt"),
    ("==", "!=", "eq.eq-to-ne"),
    ("!=", "==", "eq.ne-to-eq"),
    ("&&", "||", "logic.and-to-or"),
    ("||", "&&", "logic.or-to-and"),
    ("&", "|", "bit.and-to-or"),
    ("|", "&", "bit.or-to-and"),
    ("^", "&", "bit.xor-to-and"),
    ("<<", ">>", "bit.shl-to-shr"),
    (">>", "<<", "bit.shr-to-shl"),
];

const BINARY_JAVA: &[Swap] = &[(">>>", "<<", "bit.ushr-to-shl")];

const BINARY_PHP: &[Swap] = &[
    ("**", "*", "arith.pow-to-mul"),
    ("===", "!==", "identity.identical-to-not-identical"),
    ("!==", "===", "identity.not-identical-to-identical"),
];

const ASSIGN: &[Swap] = &[
    ("+=", "-=", "assign.add-to-sub"),
    ("-=", "+=", "assign.sub-to-add"),
    ("*=", "/=", "assign.mul-to-div"),
    ("/=", "*=", "assign.div-to-mul"),
    ("%=", "*=", "assign.mod-to-mul"),
    ("&=", "|=", "assign.and-to-or"),
    ("|=", "&=", "assign.or-to-and"),
    ("^=", "&=", "assign.xor-to-and"),
    ("<<=", ">>=", "assign.shl-to-shr"),
    (">>=", "<<=", "assign.shr-to-shl"),
];

const ASSIGN_JAVA: &[Swap] = &[(">>>=", "<<=", "assign.ushr-to-shl")];
const ASSIGN_PHP: &[Swap] = &[("**=", "*=", "assign.pow-to-mul")];

pub const ASSIGN_TO_PLAIN: &str = "assign.to-plain";
pub const INC_TO_DEC: &str = "update.inc-to-dec";
pub const DEC_TO_INC: &str = "update.dec-to-inc";
pub const NEGATE_REMOVAL: &str = "unary.negate-removal";
pub const NOT_REMOVAL: &str = "unary.not-removal";
pub const BITWISE_NOT_REMOVAL: &str = "unary.bitwise-not-removal";
pub const TRUE_TO_FALSE: &str = "bool.true-to-false";
pub const FALSE_TO_TRUE: &str = "bool.false-to-true";
pub const CONDITION_NEGATE: &str = "conditional.negate";
pub const BREAK_TO_CONTINUE: &str = "loop.break-to-continue";
pub const CONTINUE_TO_BREAK: &str = "loop.continue-to-break";
pub const CALL_REMOVAL: &str = "statement.call-removal";
pub const RETURN_TRUE: &str = "return.to-true";
pub const RETURN_FALSE: &str = "return.to-false";
pub const RETURN_ZERO: &str = "return.to-zero";
pub const RETURN_NULL: &str = "return.to-null";
pub const RETURN_EMPTY: &str = "return.to-empty";
pub const MIN_TO_MAX: &str = "method.min-to-max";
pub const MAX_TO_MIN: &str = "method.max-to-min";
pub const ADD_TO_SUBTRACT: &str = "method.add-to-subtract";
pub const SUBTRACT_TO_ADD: &str = "method.subtract-to-add";
pub const MULTIPLY_TO_DIVIDE: &str = "method.multiply-to-divide";
pub const DIVIDE_TO_MULTIPLY: &str = "method.divide-to-multiply";
pub const CONCAT_LEFT: &str = "concat.remove-left";
pub const CONCAT_RIGHT: &str = "concat.remove-right";
pub const COALESCE_LEFT: &str = "coalesce.to-value";
pub const COALESCE_RIGHT: &str = "coalesce.to-default";
pub const SPACESHIP: &str = "rel.spaceship-swap";
pub const NUMBER: &str = "number.increment";
pub const CAST_REMOVAL: &str = "cast.removal";
pub const FOREACH_EMPTY: &str = "loop.foreach-to-empty";
pub const THROW_REMOVAL: &str = "statement.throw-removal";
pub const UNWRAP: &str = "call.unwrap";

/// PHP functions whose call can become one of its arguments (its position): what the function does is then lost.
pub const UNWRAPPED: &[(&str, usize)] = &[
    ("abs", 0),
    ("array_filter", 0),
    ("array_flip", 0),
    ("array_map", 1),
    ("array_merge", 0),
    ("array_reverse", 0),
    ("array_slice", 0),
    ("array_unique", 0),
    ("array_values", 0),
    ("ceil", 0),
    ("floor", 0),
    ("lcfirst", 0),
    ("ltrim", 0),
    ("round", 0),
    ("rtrim", 0),
    ("str_pad", 0),
    ("str_replace", 2),
    ("strrev", 0),
    ("strtolower", 0),
    ("strtoupper", 0),
    ("substr", 0),
    ("trim", 0),
    ("ucfirst", 0),
    ("ucwords", 0),
    ("mb_strtolower", 0),
    ("mb_strtoupper", 0),
    ("mb_substr", 0),
];

/// True when returning `text` is the same as returning `code`, a value of the `return.*` mutators.
pub fn is_same_value(code: &str, text: &str) -> bool {
    let text = text.replace("std::", "");
    match code {
        "0" => matches!(text.as_str(), "0L" | "0.0" | "0f" | "0.0f" | "0d" | "0u" | "0U" | "0UL" | "false"),
        "0L" | "0f" | "0d" | "0.0" => matches!(text.as_str(), "0" | "0.0" | "0.0f"),
        "1" => text == "true",
        "nullptr" | "((void *)0)" => matches!(text.as_str(), "NULL" | "nullptr" | "0"),
        "{}" => matches!(text.as_str(), "nullopt" | "\"\"" | "string()" | "string{}" | "string_view{}" | "string_view()"),
        "''" => text == "\"\"",
        "[]" => text == "array()",
        "false" | "true" | "null" => text.eq_ignore_ascii_case(code),
        "java.util.Optional.empty()" => text == "Optional.empty()",
        "java.util.stream.Stream.empty()" => matches!(text.as_str(), "Stream.empty()" | "Stream.of()"),
        "java.util.Collections.emptyList()" => matches!(text.as_str(), "Collections.emptyList()" | "List.of()" | "new ArrayList<>()"),
        "java.util.Collections.emptySet()" => matches!(text.as_str(), "Collections.emptySet()" | "Set.of()" | "new HashSet<>()"),
        "java.util.Collections.emptyMap()" => matches!(text.as_str(), "Collections.emptyMap()" | "Map.of()" | "new HashMap<>()"),
        _ => false,
    }
}

/// The swaps of a binary operator.
pub fn binary(language: Language, operator: &str) -> impl Iterator<Item = &'static Swap> {
    tables(BINARY, extra_binary(language), operator)
}

/// The swaps of a compound assignment operator.
pub fn assign(language: Language, operator: &str) -> impl Iterator<Item = &'static Swap> {
    tables(ASSIGN, extra_assign(language), operator)
}

fn tables(common: &'static [Swap], extra: &'static [Swap], operator: &str) -> impl Iterator<Item = &'static Swap> {
    common.iter().chain(extra).filter(move |(from, _, _)| *from == operator)
}

fn extra_binary(language: Language) -> &'static [Swap] {
    match language {
        Language::Java => BINARY_JAVA,
        Language::Php => BINARY_PHP,
        _ => &[],
    }
}

fn extra_assign(language: Language) -> &'static [Swap] {
    match language {
        Language::Java => ASSIGN_JAVA,
        Language::Php => ASSIGN_PHP,
        _ => &[],
    }
}

/// Every mutator of a language with a description, sorted by id.
pub fn catalog(language: Language) -> Vec<(&'static str, String)> {
    let mut all: Vec<(&'static str, String)> = Vec::new();
    for table in [BINARY, extra_binary(language), ASSIGN, extra_assign(language)] {
        all.extend(table.iter().map(|(from, to, id)| (*id, format!("{from} to {to}"))));
    }

    let (min, max) = match language {
        Language::Java => ("min()", "max()"),
        Language::C => ("fmin()", "fmax()"),
        Language::Cpp => ("std::min()", "std::max()"),
        Language::Php => ("min()", "max()"),
    };
    let null = if language == Language::Cpp {
        "nullptr"
    } else if language == Language::C {
        "NULL"
    } else {
        "null"
    };
    let mut add = |id: &'static str, text: &str| all.push((id, text.to_string()));
    add(ASSIGN_TO_PLAIN, "x += y to x = y (any compound assignment)");
    add(INC_TO_DEC, "x++ to x--");
    add(DEC_TO_INC, "x-- to x++");
    add(NEGATE_REMOVAL, "-x to x");
    add(NOT_REMOVAL, "!x to x");
    add(BITWISE_NOT_REMOVAL, "~x to x");
    add(TRUE_TO_FALSE, "true to false");
    add(FALSE_TO_TRUE, "false to true");
    add(CONDITION_NEGATE, "condition to !(condition), when it has no operator of its own to swap");
    add(BREAK_TO_CONTINUE, "break to continue in a loop");
    add(CONTINUE_TO_BREAK, "continue to break");
    add(CALL_REMOVAL, "remove a call statement");
    add(RETURN_TRUE, "return x to return true");
    add(RETURN_FALSE, "return x to return false");
    add(RETURN_ZERO, "return x to return 0");
    add(RETURN_NULL, &format!("return x to return {null}"));
    add(MIN_TO_MAX, &format!("{min} to {max}"));
    add(MAX_TO_MIN, &format!("{max} to {min}"));
    if language == Language::Java {
        add(ADD_TO_SUBTRACT, "a.add(b) to a.subtract(b) (BigDecimal, BigInteger)");
        add(SUBTRACT_TO_ADD, "a.subtract(b) to a.add(b) (BigDecimal, BigInteger)");
        add(MULTIPLY_TO_DIVIDE, "a.multiply(b) to a.divide(b) (BigDecimal, BigInteger)");
        add(DIVIDE_TO_MULTIPLY, "a.divide(b) to a.multiply(b) (BigDecimal, BigInteger)");
    }

    match language {
        Language::Java => add(RETURN_EMPTY, "return x to return an empty string, list, set, map, stream or Optional"),
        Language::Cpp => add(RETURN_EMPTY, "return x to return {}, for strings, containers and std::optional"),
        Language::Php => add(RETURN_EMPTY, "return x to return '' or []"),
        Language::C => {}
    }

    if language == Language::Php {
        add(CONCAT_LEFT, "a . b to b");
        add(CONCAT_RIGHT, "a . b to a");
        add(COALESCE_LEFT, "a ?? b to a");
        add(COALESCE_RIGHT, "a ?? b to b");
        add(SPACESHIP, "a <=> b to b <=> a");
        add(NUMBER, "an integer to that integer plus one");
        add(CAST_REMOVAL, "(int) x to x (any cast)");
        add(FOREACH_EMPTY, "foreach over x to foreach over []");
        add(THROW_REMOVAL, "remove a throw statement");
        add(UNWRAP, "trim(x) to x, for functions that change their argument and return it");
    }

    all.extend(crate::reactive::catalog(language));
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
        for language in [Language::Java, Language::C, Language::Cpp, Language::Php] {
            let ids: Vec<&str> = catalog(language).iter().map(|(id, _)| *id).collect();
            let unique: std::collections::HashSet<&&str> = ids.iter().collect();
            assert_eq!(ids.len(), unique.len());
        }
    }

    #[test]
    fn patterns_name_an_id_or_a_group() {
        assert!(matches("arith.*", "arith.plus-to-minus"));
        assert!(!matches("arith.*", "assign.add-to-sub"));
        assert!(matches("rel.lt-to-le", "rel.lt-to-le"));
    }
}
