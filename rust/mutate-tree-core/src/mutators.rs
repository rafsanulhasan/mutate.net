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
    ("**", "/", "arith.pow-to-div"),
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
const ASSIGN_PHP: &[Swap] = &[("**=", "*=", "assign.pow-to-mul"), ("**=", "/=", "assign.pow-to-div")];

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
pub const EQ_TO_ASSIGN: &str = "eq.eq-to-assign";
pub const WORD_AND_TO_OR: &str = "logic.word-and-to-or";
pub const WORD_OR_TO_AND: &str = "logic.word-or-to-and";
pub const LOGIC_NEGATE: &str = "logic.negate";
pub const LOGIC_NEGATE_ALL: &str = "logic.negate-all";
pub const LOGIC_NEGATE_OPERAND: &str = "logic.negate-operand";
pub const INSTANCEOF_NEGATE: &str = "instanceof.negate";
pub const INSTANCEOF_TO_TRUE: &str = "instanceof.to-true";
pub const INSTANCEOF_TO_FALSE: &str = "instanceof.to-false";
pub const SWAP_BRANCHES: &str = "conditional.swap-branches";
pub const LOOP_TO_FALSE: &str = "loop.condition-to-false";
pub const NUMBER_DECREMENT: &str = "number.decrement";
pub const NUMBER_NEGATE: &str = "number.negate";
pub const NUMBER_ZERO_ONE: &str = "number.zero-one";
pub const CONCAT_SWAP: &str = "concat.swap";
pub const COALESCE_SWAP: &str = "coalesce.swap";
pub const ARRAY_REMOVE_FIRST: &str = "array.remove-first";
pub const ARROW_TO_GREATER: &str = "array.arrow-to-greater";
pub const SPREAD_TO_VALUE: &str = "array.spread-to-value";
pub const SPREAD_FIRST: &str = "array.spread-to-first";
pub const SPREAD_REMOVAL: &str = "array.spread-removal";
pub const YIELD_REMOVE_KEY: &str = "yield.remove-key";
pub const YIELD_GREATER: &str = "yield.arrow-to-greater";
pub const MATCH_ARM_REMOVAL: &str = "match.arm-removal";
pub const SHARED_CASE_REMOVAL: &str = "switch.shared-case-removal";
pub const CATCH_REMOVAL: &str = "catch.removal";
pub const CATCH_TYPE_REMOVAL: &str = "catch.type-removal";
pub const FINALLY_REMOVAL: &str = "finally.removal";
pub const FINALLY_UNWRAP: &str = "finally.unwrap";
pub const THROW_TO_VALUE: &str = "throw.to-value";
pub const CLONE_REMOVAL: &str = "clone.removal";
pub const NULLSAFE_REMOVAL: &str = "nullsafe.removal";
pub const RETURN_REMOVAL: &str = "return.removal";
pub const RETURN_FIRST: &str = "return.to-first-item";
pub const REGEX_NO_CARET: &str = "regex.remove-caret";
pub const REGEX_NO_DOLLAR: &str = "regex.remove-dollar";
pub const REGEX_NO_FLAG: &str = "regex.remove-flag";
pub const REGEX_NO_MATCHES: &str = "regex.no-matches";
pub const REGEX_NO_QUOTE: &str = "regex.quote-removal";
pub const ROUND_SWAP: &str = "call.round-swap";
pub const CALL_TO_TRUE: &str = "call.to-true";
pub const MB_TO_BYTES: &str = "call.mb-to-bytes";
pub const BC_TO_OPERATOR: &str = "call.bcmath-to-operator";
pub const PUBLIC_TO_PROTECTED: &str = "visibility.public-to-protected";
pub const PROTECTED_TO_PRIVATE: &str = "visibility.protected-to-private";

/// The mutators above that only PHP has, with what they do.
const PHP_ONLY: &[(&str, &str)] = &[
    (EQ_TO_ASSIGN, "$a == b to $a = b"),
    (WORD_AND_TO_OR, "and to or"),
    (WORD_OR_TO_AND, "or to and"),
    (LOGIC_NEGATE, "a && b to !(a && b), and the same for ||"),
    (LOGIC_NEGATE_ALL, "a && b to !a && !b, and the same for ||"),
    (LOGIC_NEGATE_OPERAND, "a && b to !a && b and to a && !b, and the same for ||, for operands that are a call, a variable or a constant"),
    (INSTANCEOF_NEGATE, "x instanceof T to !(x instanceof T)"),
    (INSTANCEOF_TO_TRUE, "x instanceof T to true, as an argument"),
    (INSTANCEOF_TO_FALSE, "x instanceof T to false, as an argument"),
    (SWAP_BRANCHES, "a ?: b to a ? b : a, and the same for a ? b : c when a has and, or, or xor"),
    (LOOP_TO_FALSE, "the condition of a for, while or do to false"),
    (NUMBER_DECREMENT, "an integer to that integer minus one"),
    (NUMBER_NEGATE, "return 5 to return -5"),
    (NUMBER_ZERO_ONE, "0.0 to 1.0 and 1.0 to 0.0"),
    (CONCAT_SWAP, "a . b to b . a"),
    (COALESCE_SWAP, "a ?? b to b ?? a"),
    (ARRAY_REMOVE_FIRST, "[a, b] to [b]"),
    (ARROW_TO_GREATER, "[a => b] to [a > b], when a or b is a property or a method call"),
    (SPREAD_TO_VALUE, "[...x] to x"),
    (SPREAD_FIRST, "[...x, y] to [[...x][0], y]"),
    (SPREAD_REMOVAL, "[...x, y] to [x, y]"),
    (YIELD_REMOVE_KEY, "yield a => b to yield b"),
    (YIELD_GREATER, "yield a => b to yield a > b"),
    (MATCH_ARM_REMOVAL, "remove an arm of a match, or one of the values of an arm"),
    (SHARED_CASE_REMOVAL, "case 1: case 2: to case 2: and to case 1:"),
    (CATCH_REMOVAL, "remove one of several catch blocks"),
    (CATCH_TYPE_REMOVAL, "catch (A | B) to catch (B) and to catch (A)"),
    (FINALLY_REMOVAL, "remove a finally block that has a catch before it"),
    (FINALLY_UNWRAP, "try { a } finally { b } to a; b"),
    (THROW_TO_VALUE, "a ?? throw b to a ?? b (any throw that is part of an expression)"),
    (CLONE_REMOVAL, "clone x to x"),
    (NULLSAFE_REMOVAL, "a?->b to a->b"),
    (RETURN_REMOVAL, "remove a return statement"),
    (RETURN_FIRST, "return $x to return only the first item of the array $x"),
    (REGEX_NO_CARET, "'/^a$/' to '/a$/' in preg_match()"),
    (REGEX_NO_DOLLAR, "'/^a$/' to '/^a/' in preg_match()"),
    (REGEX_NO_FLAG, "'/a/i' to '/a/' in preg_match(), for each flag"),
    (REGEX_NO_MATCHES, "preg_match(a, b, $m) to (int) ($m = [])"),
    (REGEX_NO_QUOTE, "preg_quote(x) to x"),
    (ROUND_SWAP, "floor(), ceil() and round() to each other"),
    (CALL_TO_TRUE, "array_any() and array_all() to true"),
    (MB_TO_BYTES, "mb_strlen() to strlen(), and the same for the other mb_ functions"),
    (BC_TO_OPERATOR, "bcadd(a, b) to (string) (a + b), and the same for the other bc functions"),
    (PUBLIC_TO_PROTECTED, "a public method to protected"),
    (PROTECTED_TO_PRIVATE, "a protected method to private"),
];

/// Which arguments a call can become.
pub enum Unwrapped {
    At(&'static [usize]),
    /// Each from this one on.
    From(usize),
    /// Each but this many at the end, which are functions.
    Before(usize),
}

use Unwrapped::{At, Before, From};

/// PHP functions whose call can become one of its arguments: what the function does is then lost.
pub const UNWRAPPED: &[(&str, Unwrapped)] = &[
    ("abs", At(&[0])),
    ("array_change_key_case", At(&[0])),
    ("array_chunk", At(&[0])),
    ("array_column", At(&[0])),
    ("array_combine", At(&[0, 1])),
    ("array_diff", At(&[0])),
    ("array_diff_assoc", At(&[0])),
    ("array_diff_key", At(&[0])),
    ("array_diff_uassoc", At(&[0])),
    ("array_diff_ukey", At(&[0])),
    ("array_filter", At(&[0])),
    ("array_flip", At(&[0])),
    ("array_intersect", From(0)),
    ("array_intersect_assoc", From(0)),
    ("array_intersect_key", From(0)),
    ("array_intersect_uassoc", Before(1)),
    ("array_intersect_ukey", Before(1)),
    ("array_keys", At(&[0])),
    ("array_map", From(1)),
    ("array_merge", From(0)),
    ("array_merge_recursive", From(0)),
    ("array_pad", At(&[0])),
    ("array_reduce", At(&[2])),
    ("array_replace", From(0)),
    ("array_replace_recursive", From(0)),
    ("array_reverse", At(&[0])),
    ("array_slice", At(&[0])),
    ("array_splice", At(&[0])),
    ("array_udiff", At(&[0])),
    ("array_udiff_assoc", At(&[0])),
    ("array_udiff_uassoc", At(&[0])),
    ("array_uintersect", Before(1)),
    ("array_uintersect_assoc", Before(1)),
    ("array_uintersect_uassoc", Before(2)),
    ("array_unique", At(&[0])),
    ("array_values", At(&[0])),
    ("ceil", At(&[0])),
    ("floor", At(&[0])),
    ("lcfirst", At(&[0])),
    ("ltrim", At(&[0])),
    ("mb_strtolower", At(&[0])),
    ("mb_strtoupper", At(&[0])),
    ("mb_substr", At(&[0])),
    ("round", At(&[0])),
    ("rtrim", At(&[0])),
    ("str_ireplace", At(&[2])),
    ("str_pad", At(&[0])),
    ("str_repeat", At(&[0])),
    ("str_replace", At(&[2])),
    ("str_shuffle", At(&[0])),
    ("strrev", At(&[0])),
    ("strtolower", At(&[0])),
    ("strtoupper", At(&[0])),
    ("substr", At(&[0])),
    ("trim", At(&[0])),
    ("ucfirst", At(&[0])),
    ("ucwords", At(&[0])),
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
        for (id, text) in PHP_ONLY {
            add(id, text);
        }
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
