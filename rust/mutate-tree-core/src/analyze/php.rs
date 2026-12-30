//! The mutants only PHP has: every kind that Infection makes by default and that the other languages of this engine
//! do not share.
//!
//! What cannot hold a switch is mutated in another way. A `match`, a `switch`, a `try` and an array are written a second
//! time with the change in it. A default value must be a constant expression, so a constant that is set when PHP starts
//! picks it. A method that is no longer public checks at its start who called it.

use tree_sitter::Node;

use super::{SiteKind, Walker, php_integer};
use crate::mutators as m;
use crate::php_types::{Ancestors, Visibility};

/// Functions that take their first argument by reference: a call in it cannot become a `?:`.
const BY_REFERENCE: &[&str] = &[
    "array_multisort",
    "array_pop",
    "array_push",
    "array_shift",
    "array_splice",
    "array_unshift",
    "array_walk",
    "arsort",
    "asort",
    "end",
    "krsort",
    "ksort",
    "next",
    "prev",
    "reset",
    "rsort",
    "shuffle",
    "sort",
    "uasort",
    "uksort",
    "usort",
];

/// Functions that never return less than 0.
const NOT_NEGATIVE: &[&str] = &[
    "array_push",
    "array_unshift",
    "count",
    "filesize",
    "grapheme_strlen",
    "iconv_strlen",
    "iterator_count",
    "levenshtein",
    "mb_strlen",
    "mb_strwidth",
    "ob_get_length",
    "preg_match",
    "preg_match_all",
    "sizeof",
    "strcspn",
    "strlen",
    "strspn",
    "substr_count",
];

const REGEX_FLAGS: &str = "gmixXsuUAJD";

/// Magic methods stay as they are: PHP calls them itself.
const MAGIC: &[&str] = &[
    "__construct",
    "__destruct",
    "__call",
    "__callstatic",
    "__get",
    "__set",
    "__isset",
    "__unset",
    "__sleep",
    "__wakeup",
    "__serialize",
    "__unserialize",
    "__tostring",
    "__invoke",
    "__set_state",
    "__clone",
    "__debuginfo",
];

/// `node` without parentheses around it.
fn bare(mut node: Node) -> Node {
    while node.kind() == "parenthesized_expression"
        && let Some(inner) = node.named_child(0)
    {
        node = inner;
    }

    node
}

/// The parent of `node`, past parentheses.
fn above(node: Node) -> Option<Node> {
    let mut parent = node.parent();
    while let Some(p) = parent.filter(|p| p.kind() == "parenthesized_expression") {
        parent = p.parent();
    }

    parent
}

/// True when `node` binds less tightly than what may be around it, once it is out of its place.
pub(super) fn binds(node: Node) -> bool {
    matches!(
        node.kind(),
        "binary_expression"
            | "conditional_expression"
            | "assignment_expression"
            | "reference_assignment_expression"
            | "augmented_assignment_expression"
            | "arrow_function"
            | "cast_expression"
            | "unary_op_expression"
            | "throw_expression"
            | "yield_expression"
            | "print_intrinsic"
            | "include_expression"
            | "include_once_expression"
            | "require_expression"
            | "require_once_expression"
    )
}

/// True when `node` holds something that a second copy of the code cannot have: a static variable or a label is declared
/// once per function.
fn is_unique(node: Node) -> bool {
    let mut cursor = node.walk();
    matches!(node.kind(), "function_static_declaration" | "named_label_statement")
        || (!matches!(node.kind(), "anonymous_function" | "method_declaration" | "function_definition")
            && node.named_children(&mut cursor).any(is_unique))
}

/// True when the function whose body is `node` is a generator.
fn yields(node: Node) -> bool {
    let mut cursor = node.walk();
    node.kind() == "yield_expression"
        || (!matches!(node.kind(), "anonymous_function" | "arrow_function" | "method_declaration" | "function_definition")
            && node.named_children(&mut cursor).any(yields))
}

impl<'a> Walker<'a> {
    fn sign(&self, node: Node<'a>) -> String {
        match node.kind() {
            "binary_expression" => self.operator(node).map_or(String::new(), |o| self.text(o).to_ascii_lowercase()),
            _ => String::new(),
        }
    }

    /// `node` with some of its parts written anew.
    fn edited(&self, node: Node, edits: &[(usize, usize, String)]) -> String {
        let mut text = String::new();
        let mut at = node.start_byte();
        for (start, end, with) in edits {
            text.push_str(&self.source[at..*start]);
            text.push_str(with);
            at = *end;
        }

        text + &self.source[at..node.end_byte()]
    }

    /// The text of an operand that goes to another place.
    fn operand(&self, node: Node<'a>) -> String {
        if binds(node) { format!("({})", self.text(node)) } else { self.text(node).to_string() }
    }

    fn is_name(&self, node: Node<'a>, name: &str) -> bool {
        self.text(node).trim_start_matches('\\').eq_ignore_ascii_case(name)
    }

    /// The function a call names, in lower case; `None` for a call of a value.
    fn called(&self, call: Node<'a>) -> Option<String> {
        if call.kind() != "function_call_expression" {
            return None;
        }

        let function = call.child_by_field_name("function")?;
        matches!(function.kind(), "name" | "qualified_name").then(|| self.text(function).trim_start_matches('\\').to_ascii_lowercase())
    }

    /// The arguments of a call that have a place: those before the first one with a name or `...`.
    fn placed_arguments(&self, call: Node<'a>) -> Vec<Node<'a>> {
        let Some(arguments) = call.child_by_field_name("arguments") else {
            return Vec::new();
        };
        self.children(arguments)
            .into_iter()
            .take_while(|a| a.kind() == "argument" && a.child_by_field_name("name").is_none() && !self.text(*a).starts_with("..."))
            .filter_map(|a| a.named_child(0))
            .collect()
    }

    /// True for a call whose result goes to a parameter by reference.
    pub(super) fn is_by_reference(&self, node: Node<'a>) -> bool {
        node.kind().ends_with("call_expression")
            && node.parent().filter(|p| p.kind() == "argument").is_some_and(|argument| {
                argument.parent().and_then(|arguments| arguments.parent()).is_some_and(|call| {
                    self.called(call).is_some_and(|name| BY_REFERENCE.contains(&name.as_str()))
                        && self.placed_arguments(call).first() == Some(&node)
                })
            })
    }

    /// Adds the mutants of `node` itself, not of what is in it.
    pub(super) fn php(&mut self, node: Node<'a>) {
        match node.kind() {
            "binary_expression" => self.php_binary(node),
            "conditional_expression" => self.php_ternary(node),
            "array_creation_expression" => self.php_array(node),
            "yield_expression" => self.php_yield(node),
            "match_expression" => self.php_match(node),
            "switch_statement" => self.php_switch(node),
            "try_statement" => self.php_try(node),
            "throw_expression" => self.php_throw(node),
            "return_statement" => self.php_return(node),
            "function_call_expression" => self.php_call(node),
            "nullsafe_member_call_expression" | "nullsafe_member_access_expression" => self.php_nullsafe(node),
            "integer" => self.php_integer(node),
            "float" => self.php_float(node),
            "while_statement" | "do_statement" | "for_statement" => self.php_loop(node),
            "break_statement" | "continue_statement" => self.php_jump(node),
            "clone_expression" => {
                if let Some(value) = self.children(node).first().filter(|c| c.kind() != "arguments") {
                    self.expr(m::CLONE_REMOVAL, node, self.text(*value).to_string());
                }
            }
            _ => {}
        }
    }

    // Operators

    fn php_binary(&mut self, node: Node<'a>) {
        let (Some(operator), Some(left), Some(right)) =
            (self.operator(node), node.child_by_field_name("left"), node.child_by_field_name("right"))
        else {
            return;
        };
        match self.sign(node).as_str() {
            "and" => self.expr(m::WORD_AND_TO_OR, node, self.swap(node, operator, "or")),
            "or" => self.expr(m::WORD_OR_TO_AND, node, self.swap(node, operator, "and")),
            "==" if left.kind() == "variable_name" => self.expr(m::EQ_TO_ASSIGN, node, self.swap(node, operator, "=")),
            "??" => self.php_coalesce(node, left, right),
            "." => {
                // `a . b . c` is `(a . b) . c`: its last two change places.
                let code = match left.kind() == "binary_expression" && self.sign(left) == "." {
                    true => {
                        let (Some(first), Some(second)) = (left.child_by_field_name("left"), left.child_by_field_name("right")) else {
                            return;
                        };
                        format!("{} . {} . {}", self.text(first), self.operand(right), self.operand(second))
                    }
                    false => format!("{} . {}", self.operand(right), self.operand(left)),
                };
                if self.text(left) != self.text(right) {
                    self.expr(m::CONCAT_SWAP, node, code);
                }
            }
            "&&" | "||" => self.php_logic(node),
            "instanceof" => {
                let parent = above(node);
                let kind = parent.map_or("", |p| p.kind());
                let is_condition = parent.is_some_and(|p| {
                    p.child_by_field_name("condition").is_some_and(|c| bare(c) == node)
                        && !matches!(kind, "match_expression" | "switch_statement")
                });
                if kind == "argument" {
                    self.expr(m::INSTANCEOF_TO_TRUE, node, "true".to_string());
                    self.expr(m::INSTANCEOF_TO_FALSE, node, "false".to_string());
                } else if !is_condition && !(kind == "unary_op_expression" && parent.is_some_and(|p| self.text(p).starts_with('!'))) {
                    // A condition is negated by conditional.negate.
                    self.expr(m::INSTANCEOF_NEGATE, node, format!("!({})", self.text(node)));
                }
            }
            _ => {}
        }
    }

    fn php_coalesce(&mut self, node: Node<'a>, left: Node<'a>, right: Node<'a>) {
        if matches!(left.kind(), "class_constant_access_expression" | "name" | "boolean" | "null") || right.kind() == "null" {
            return;
        }

        let inner = (right.kind() == "binary_expression" && self.sign(right) == "??")
            .then(|| right.child_by_field_name("left").zip(right.child_by_field_name("right")))
            .flatten();
        let code = match inner {
            Some((second, last)) => format!("{} ?? {} ?? {}", self.operand(second), self.operand(left), self.text(last)),
            None => format!("{} ?? {}", self.operand(right), self.operand(left)),
        };
        self.expr(m::COALESCE_SWAP, node, code);
    }

    /// The operands of `a && b && c`.
    fn operands(&self, node: Node<'a>, sign: &str, into: &mut Vec<Node<'a>>) {
        let inner = bare(node);
        if self.sign(inner) == sign
            && let (Some(left), Some(right)) = (inner.child_by_field_name("left"), inner.child_by_field_name("right"))
        {
            self.operands(left, sign, into);
            self.operands(right, sign, into);
        } else {
            into.push(node);
        }
    }

    fn php_logic(&mut self, node: Node<'a>) {
        let sign = self.sign(node);
        let parent = above(node);
        if parent.is_some_and(|p| self.sign(p) == sign) {
            return;
        }

        if !parent.is_some_and(|p| p.kind() == "unary_op_expression" && self.text(p).starts_with('!')) {
            self.expr(m::LOGIC_NEGATE, node, format!("!({})", self.text(node)));
        }

        let mut operands = Vec::new();
        self.operands(node, &sign, &mut operands);
        let mut edits = Vec::new();
        for &operand in &operands {
            let inner = bare(operand);
            let (start, end) = (operand.start_byte(), operand.end_byte());
            if matches!(
                inner.kind(),
                "function_call_expression"
                    | "member_call_expression"
                    | "scoped_call_expression"
                    | "variable_name"
                    | "subscript_expression"
                    | "class_constant_access_expression"
            ) {
                let code = self.edited(node, &[(start, end, format!("!{}", self.text(operand)))]);
                self.expr(m::LOGIC_NEGATE_OPERAND, node, code);
            }

            // `$a === false` has a mutant of its own that says the same.
            let is_flag = matches!(self.sign(inner).as_str(), "===" | "!==") && self.children(inner).iter().any(|c| c.kind() == "boolean");
            if is_flag {
                continue;
            }

            let value = inner
                .child_by_field_name("argument")
                .filter(|_| inner.kind() == "unary_op_expression" && self.text(inner).starts_with('!'));
            edits.push((start, end, value.map_or_else(|| format!("!({})", self.text(operand)), |v| self.operand(v))));
        }

        if !edits.is_empty() {
            self.expr(m::LOGIC_NEGATE_ALL, node, self.edited(node, &edits));
        }
    }

    /// Swaps the branches, where that is not the same as negating the condition, which has a mutant already.
    fn php_ternary(&mut self, node: Node<'a>) {
        let (Some(condition), Some(alternative)) = (node.child_by_field_name("condition"), node.child_by_field_name("alternative")) else {
            return;
        };
        let body = node.child_by_field_name("body");
        if body.is_none() || matches!(self.sign(bare(condition)).as_str(), "and" | "or" | "xor") {
            let code = format!("{} ? {} : {}", self.text(condition), self.operand(alternative), self.operand(body.unwrap_or(condition)));
            self.expr(m::SWAP_BRANCHES, node, code);
        }
    }

    // Values

    fn php_integer(&mut self, node: Node<'a>) {
        let Some(value) = php_integer(self.text(node)) else {
            return;
        };
        let parent = node.parent();
        let is_negative = parent.is_some_and(|p| p.kind() == "unary_op_expression" && self.text(p).starts_with('-'));
        if !is_negative && value != 0 && parent.is_some_and(|p| p.kind() == "return_statement") {
            self.expr(m::NUMBER_NEGATE, node, format!("-{value}"));
        }

        if !self.is_weak_decrement(node, value, is_negative) {
            self.expr(m::NUMBER_DECREMENT, node, (value - 1).to_string());
        }
    }

    /// True when one less changes nothing, or no more than another mutant does.
    fn is_weak_decrement(&self, node: Node<'a>, value: i64, is_negative: bool) -> bool {
        let mut parent = above(node);
        if is_negative {
            parent = parent.and_then(above);
        }

        let Some(parent) = parent else {
            return false;
        };
        let sign = self.sign(parent);
        // The boundary of `<` and the like has mutants of its own.
        if matches!(sign.as_str(), "<" | "<=" | ">" | ">=") {
            return true;
        }

        if is_negative {
            // The limits 0 and -1 of preg_split are the same.
            return value == 1 && self.is_argument_of(parent, "preg_split");
        }

        let is_length = |n: Node<'a>| {
            let name = match n.kind() {
                "variable_name" => Some(n),
                kind if kind.contains("member_") => n.child_by_field_name("name"),
                _ => None,
            };
            name.is_some_and(|name| {
                let name = self.text(name).to_ascii_lowercase();
                ["count", "length", "numberof"].iter().any(|word| name.contains(word))
            })
        };
        let is_comparison = matches!(sign.as_str(), "==" | "!=" | "<>" | "===" | "!==");
        let assigned = parent.child_by_field_name("left").filter(|_| parent.kind() == "assignment_expression");
        match value {
            0 => {
                (parent.kind() == "subscript_expression")
                    || self.is_argument_of(parent, "preg_split")
                    || assigned.is_some_and(is_length)
                    || (is_comparison
                        && self
                            .children(parent)
                            .iter()
                            .any(|side| is_length(*side) || self.called(*side).is_some_and(|name| NOT_NEGATIVE.contains(&name.as_str()))))
            }
            1 => {
                is_comparison
                    || assigned.is_some()
                    || (parent.kind() == "return_statement"
                        && self.functions.last().is_some_and(|returns| returns.iter().any(|(id, _)| *id == m::RETURN_ZERO)))
            }
            _ => assigned.is_some_and(is_length),
        }
    }

    fn is_argument_of(&self, argument: Node<'a>, function: &str) -> bool {
        argument.kind() == "argument"
            && argument.parent().and_then(|a| a.parent()).and_then(|call| self.called(call)).is_some_and(|name| name == function)
    }

    fn php_float(&mut self, node: Node<'a>) {
        let Ok(value) = self.text(node).replace('_', "").parse::<f64>() else {
            return;
        };
        let parent = above(node);
        if value != 0.0 && node.parent().is_some_and(|p| p.kind() == "return_statement") {
            self.expr(m::NUMBER_NEGATE, node, format!("-{}", self.text(node)));
        }

        let compared = parent.filter(|p| p.kind() == "unary_op_expression").map_or(parent, above);
        if (value == 0.0 || value == 1.0) && !compared.is_some_and(|p| matches!(self.sign(p).as_str(), "<" | "<=" | ">" | ">=")) {
            // `return 1.0` to `return 0.0` is a mutant of the return.
            let returns_zero = parent.is_some_and(|p| p.kind() == "return_statement")
                && self.functions.last().is_some_and(|returns| returns.iter().any(|(id, _)| *id == m::RETURN_ZERO));
            if value == 0.0 {
                self.expr(m::NUMBER_ZERO_ONE, node, "1.0".to_string());
            } else if !returns_zero {
                self.expr(m::NUMBER_ZERO_ONE, node, "0.0".to_string());
            }
        }
    }

    fn php_array(&mut self, node: Node<'a>) {
        let items = self.children(node);
        let Some(&first) = items.first() else {
            return;
        };

        let parent = node.parent();
        let is_looked_up = parent.is_some_and(|p| self.is_argument_of(p, "in_array") || self.is_argument_of(p, "array_key_exists"));
        let is_unpacked = parent
            .filter(|p| p.kind() == "assignment_expression")
            .and_then(|p| p.child_by_field_name("left"))
            .is_some_and(|left| left.kind() == "list_literal" && self.children(left).len() >= items.len());
        if !is_looked_up && !is_unpacked {
            let end = items.get(1).map_or_else(
                || {
                    // With the comma after a last item.
                    let rest = &self.source[first.end_byte()..node.end_byte()];
                    first.end_byte() + rest.rfind([']', ')']).unwrap_or(0)
                },
                |second| second.start_byte(),
            );
            self.part(m::ARRAY_REMOVE_FIRST, node, first.start_byte(), end, String::new());
        }

        for &item in &items {
            let parts = self.children(item);
            let (start, end) = (item.start_byte(), item.end_byte());
            match parts[..] {
                [spread] if spread.kind() == "variadic_unpacking" => {
                    let Some(&value) = self.children(spread).first() else {
                        continue;
                    };
                    let value = self.text(value).to_string();
                    if items.len() == 1 {
                        self.expr(m::SPREAD_TO_VALUE, node, value.clone());
                    }

                    self.part(m::SPREAD_FIRST, node, start, end, format!("[...{value}][0]"));
                    self.part(m::SPREAD_REMOVAL, node, start, end, value);
                }
                [key, value] => {
                    // `=>` for `>` is a slip of the keyboard; with a call or a property the change can do more than lose a key.
                    let acts = |n: Node| n.kind().contains("member_");
                    if value.kind() != "by_ref" && (acts(key) || acts(value)) {
                        let code = format!("{} > {}", self.operand(key), self.operand(value));
                        self.part(m::ARROW_TO_GREATER, node, start, end, code);
                    }
                }
                _ => {}
            }
        }
    }

    /// Adds a mutant that writes the expression `node` again with another text between `start` and `end`.
    fn part(&mut self, id: &'static str, node: Node<'a>, start: usize, end: usize, with: String) {
        let code = self.edited(node, &[(start, end, with.clone())]);
        self.add_at(id, SiteKind::Expr, node, (start, end), code, with);
    }

    fn php_yield(&mut self, node: Node<'a>) {
        let Some(item) = self.children(node).first().copied().filter(|i| i.kind() == "array_element_initializer") else {
            return;
        };
        if let [key, value] = self.children(item)[..] {
            self.expr(m::YIELD_REMOVE_KEY, node, format!("yield {}", self.text(value)));
            self.expr(m::YIELD_GREATER, node, format!("yield {} > {}", self.operand(key), self.operand(value)));
        }
    }

    // Calls

    fn php_call(&mut self, node: Node<'a>) {
        let Some(name) = self.called(node) else {
            return;
        };
        let arguments = self.placed_arguments(node);
        let texts: Vec<String> = arguments.iter().map(|a| self.text(*a).to_string()).collect();
        // `trim(...)` is no call.
        if texts.is_empty() {
            return;
        }

        if matches!(name.as_str(), "floor" | "ceil" | "round") {
            for to in ["floor", "ceil", "round"].into_iter().filter(|to| *to != name) {
                self.expr(m::ROUND_SWAP, node, format!("{to}({})", texts[0]));
            }
        }

        if matches!(name.as_str(), "array_any" | "array_all") {
            self.expr(m::CALL_TO_TRUE, node, "true".to_string());
        }

        if let Some(code) = self.bytes(&name, &texts) {
            self.expr(m::MB_TO_BYTES, node, code);
        }

        let operand = |at: usize| self.operand(arguments[at]);
        let sum = match (name.as_str(), texts.len()) {
            ("bcadd", 2..) => Some("+"),
            ("bcsub", 2..) => Some("-"),
            ("bcmul", 2..) => Some("*"),
            ("bcdiv", 2..) => Some("/"),
            ("bcmod", 2..) => Some("%"),
            ("bcpow", 2..) => Some("**"),
            _ => None,
        };
        let code = match (name.as_str(), texts.len()) {
            _ if sum.is_some() => Some(format!("(string) ({} {} {})", operand(0), sum.unwrap_or_default(), operand(1))),
            ("bccomp", 2..) => Some(format!("{} <=> {}", operand(0), operand(1))),
            ("bcsqrt", _) => Some(format!("(string) \\sqrt({})", texts[0])),
            ("bcpowmod", 3..) => Some(format!("(string) (\\pow({}, {}) % {})", texts[0], texts[1], operand(2))),
            _ => None,
        };
        if let Some(code) = code {
            self.expr(m::BC_TO_OPERATOR, node, code);
        }

        match name.as_str() {
            "preg_quote" => self.expr(m::REGEX_NO_QUOTE, node, self.operand(arguments[0])),
            "preg_match" => {
                if let Some(matches) = texts.get(2) {
                    self.expr(m::REGEX_NO_MATCHES, node, format!("(int) ({matches} = [])"));
                }

                self.php_regex(node, arguments[0]);
            }
            _ => {}
        }
    }

    /// The call of the function that counts bytes where `name` counts characters.
    fn bytes(&self, name: &str, arguments: &[String]) -> Option<String> {
        let (to, most) = match name {
            "mb_chr" => ("chr", 1),
            "mb_ord" => ("ord", 1),
            "mb_parse_str" => ("parse_str", 2),
            "mb_send_mail" => ("mail", 5),
            "mb_strcut" => ("substr", 3),
            "mb_stripos" => ("stripos", 3),
            "mb_stristr" => ("stristr", 3),
            "mb_strlen" => ("strlen", 1),
            "mb_strpos" => ("strpos", 3),
            "mb_strrchr" => ("strrchr", 2),
            "mb_strripos" => ("strripos", 3),
            "mb_strrpos" => ("strrpos", 3),
            "mb_strstr" => ("strstr", 3),
            "mb_strtolower" => ("strtolower", 1),
            "mb_strtoupper" => ("strtoupper", 1),
            "mb_str_split" => ("str_split", 2),
            "mb_substr_count" => ("substr_count", 2),
            "mb_substr" => ("substr", 3),
            "mb_convert_case" => match arguments.get(1)?.trim_start_matches('\\') {
                "MB_CASE_UPPER" | "MB_CASE_UPPER_SIMPLE" | "0" | "4" => ("strtoupper", 1),
                "MB_CASE_LOWER" | "MB_CASE_LOWER_SIMPLE" | "MB_CASE_FOLD" | "MB_CASE_FOLD_SIMPLE" | "1" | "3" | "5" | "7" => {
                    ("strtolower", 1)
                }
                "MB_CASE_TITLE" | "MB_CASE_TITLE_SIMPLE" | "2" | "6" => ("ucwords", 1),
                _ => return None,
            },
            _ => return None,
        };
        Some(format!("\\{to}({})", arguments[..arguments.len().min(most)].join(", ")))
    }

    /// `^`, `$` and the flags of a pattern that is written out.
    fn php_regex(&mut self, call: Node<'a>, pattern: Node<'a>) {
        let parts = self.children(pattern);
        if !matches!(pattern.kind(), "string" | "encapsed_string")
            || parts.iter().any(|p| !matches!(p.kind(), "string_content" | "escape_sequence"))
        {
            return;
        }

        let from = pattern.start_byte() + 1;
        let text = &self.source[from..pattern.end_byte() - 1];
        let Some(delimiter) = text.chars().next().filter(|c| !c.is_alphanumeric() && !c.is_whitespace() && !matches!(c, '_' | '\\')) else {
            return;
        };
        let Some(close) = text.rfind(|c: char| !REGEX_FLAGS.contains(c)).filter(|close| *close > 0) else {
            return;
        };
        let (body, flags) = (&text[delimiter.len_utf8()..close], &text[close + text[close..].chars().next().map_or(1, char::len_utf8)..]);
        let same = text[close..].starts_with(delimiter);
        let without = |walker: &Self, at: usize| walker.edited(call, &[(from + at, from + at + 1, String::new())]);
        let body_start = delimiter.len_utf8();
        if same && body.starts_with('^') && !body[1..].contains('^') {
            self.expr(m::REGEX_NO_CARET, call, without(self, body_start));
        }

        if same && body.find('$') == Some(body.len().wrapping_sub(1)) {
            self.expr(m::REGEX_NO_DOLLAR, call, without(self, close - 1));
        }

        // A bracket pair, `{a}i`, is a delimiter too.
        if same || matches!(delimiter, '(' | '[' | '{' | '<') {
            let first = text.len() - flags.len();
            for at in 0..flags.len() {
                self.expr(m::REGEX_NO_FLAG, call, without(self, first + at));
            }
        }
    }

    /// `a?->b` to `a->b`. After a null, `?->` skips the rest of the chain, so the whole of it is written twice.
    fn php_nullsafe(&mut self, node: Node<'a>) {
        let mut cursor = node.walk();
        let Some(token) = node.children(&mut cursor).find(|c| c.kind() == "?->") else {
            return;
        };
        let mut top = node;
        while let Some(parent) = top.parent() {
            let is_part = match parent.kind() {
                "member_access_expression"
                | "member_call_expression"
                | "nullsafe_member_access_expression"
                | "nullsafe_member_call_expression" => parent.child_by_field_name("object") == Some(top),
                "scoped_call_expression" | "scoped_property_access_expression" => parent.child_by_field_name("scope") == Some(top),
                "subscript_expression" => parent.named_child(0) == Some(top),
                "function_call_expression" => top.kind() == "arguments" || parent.child_by_field_name("function") == Some(top),
                // These take a missing value for null, but only in what is right in them.
                "binary_expression" => self.sign(parent) == "??" && parent.child_by_field_name("left") == Some(top),
                "argument" => parent
                    .parent()
                    .and_then(|a| a.parent())
                    .and_then(|c| self.called(c))
                    .is_some_and(|f| matches!(f.as_str(), "isset" | "empty")),
                "arguments" => top.kind() == "argument",
                "encapsed_string" => true,
                _ => false,
            };
            if !is_part {
                break;
            }

            top = parent;
        }

        // Not in a heredoc, nor where a value is written to.
        if top.parent().is_some_and(|p| matches!(p.kind(), "heredoc_body" | "unset_statement" | "by_ref"))
            || matches!(top.kind(), "argument" | "arguments")
        {
            return;
        }

        let code = self.swap(top, token, "->");
        self.add(m::NULLSAFE_REMOVAL, SiteKind::Expr, top, node, code, self.swap(node, token, "->"));
    }

    // Statements

    fn php_throw(&mut self, node: Node<'a>) {
        let parent = node.parent();
        // A statement has statement.throw-removal. In the default arm of a match nothing else could happen.
        if parent.is_some_and(|p| matches!(p.kind(), "expression_statement" | "match_default_expression")) {
            return;
        }

        if let Some(&value) = self.children(node).first() {
            self.expr(m::THROW_TO_VALUE, node, self.text(value).to_string());
        }
    }

    fn php_loop(&mut self, node: Node<'a>) {
        let condition = node.child_by_field_name("condition");
        let sequence = condition.is_some_and(|c| c.kind() == "sequence_expression");
        match condition {
            Some(condition) if !sequence => {
                let condition = bare(condition);
                if !self.is_name(condition, "false") {
                    self.expr(m::LOOP_TO_FALSE, condition, "false".to_string());
                }
            }
            _ if node.kind() == "for_statement" && self.in_function => {
                // `for (a; ; b)` and `for (a; b, c; d)`: only `a` runs.
                let code = node.child_by_field_name("initialize").map_or(String::new(), |i| format!("for ({}; false;) {{}}", self.text(i)));
                self.add(m::LOOP_TO_FALSE, SiteKind::Stmt, node, condition.unwrap_or(node), code, "false".to_string());
            }
            _ => {}
        }
    }

    /// `break 2` and `continue 2`, which the shared code leaves alone.
    fn php_jump(&mut self, node: Node<'a>) {
        if self.children(node).is_empty() || !self.in_function {
            return;
        }

        let in_loop = self.jumps.last() == Some(&super::Jump::Loop);
        if node.kind() == "continue_statement" {
            self.add(m::CONTINUE_TO_BREAK, SiteKind::Return, node, node, "break;".to_string(), "break;".to_string());
        } else {
            // In a switch, `continue` is another word for `break`, with a warning.
            let code = if in_loop { "continue;" } else { "break;" };
            self.add(m::BREAK_TO_CONTINUE, SiteKind::Return, node, node, code.to_string(), "continue;".to_string());
        }
    }

    fn php_return(&mut self, node: Node<'a>) {
        if !self.in_function {
            return;
        }

        let mut function = node;
        while let Some(parent) = function.parent() {
            function = parent;
            if matches!(function.kind(), "function_definition" | "method_declaration" | "anonymous_function") {
                break;
            }
        }

        let declared = function.child_by_field_name("return_type").map(|t| self.text(t).trim().to_ascii_lowercase());
        let value = self.children(node).first().copied();
        let mut last = node;
        let mut is_last = true;
        while last != function {
            let mut next = last.next_named_sibling();
            while let Some(sibling) = next.filter(|n| n.kind().ends_with("comment")) {
                next = sibling.next_named_sibling();
            }

            is_last &= next.is_none();
            let Some(parent) = last.parent() else {
                break;
            };
            last = parent;
        }

        // The end of the function returns null as well.
        let is_null = value.is_none_or(|v| v.kind() == "null");
        if !is_last || (declared.is_none() && !is_null) {
            self.add(m::RETURN_REMOVAL, SiteKind::Stmt, node, node, String::new(), String::new());
        }

        let Some(value) = value else {
            return;
        };
        if declared.is_none() {
            let text = self.text(value);
            if text == "$this" {
                self.add(m::RETURN_NULL, SiteKind::Return, node, value, "return null;".to_string(), "null".to_string());
            } else if matches!(value.kind(), "function_call_expression" | "object_creation_expression") {
                self.add(m::RETURN_NULL, SiteKind::Return, node, value, format!("{text}; return null;"), "null".to_string());
            }
        }

        if declared.as_deref() == Some("array") && value.kind() == "variable_name" {
            let name = self.text(value);
            self.expr(m::RETURN_FIRST, value, format!("\\count({name}) > 1 ? \\array_slice({name}, 0, 1, true) : {name}"));
        }
    }

    /// Adds a mutant that writes `node`, a statement or an expression, again without the source from `start` to `end`.
    fn without(&mut self, id: &'static str, node: Node<'a>, start: usize, end: usize) {
        if !is_unique(node) {
            let code = self.edited(node, &[(start, end, String::new())]);
            let shown = self.source[start..end].trim_end();
            let end = start + shown.len();
            self.rewritten(id, node, start, end, code, String::new());
        }
    }

    /// Adds a mutant that writes all of `node` again, as `code`, to change what is between `start` and `end`.
    fn rewritten(&mut self, id: &'static str, node: Node<'a>, start: usize, end: usize, code: String, replacement: String) {
        let kind = if node.kind().ends_with("_statement") { SiteKind::Stmt } else { SiteKind::Expr };
        if kind == SiteKind::Expr || self.in_function {
            self.add_at(id, kind, node, (start, end), code, replacement);
        }
    }

    fn php_match(&mut self, node: Node<'a>) {
        let Some(body) = node.child_by_field_name("body") else {
            return;
        };
        let arms = self.children(body);
        if arms.len() < 2 {
            return;
        }

        for &arm in &arms {
            let conditions = arm.child_by_field_name("conditional_expressions").map_or(Vec::new(), |c| self.children(c));
            if conditions.len() > 1 {
                for i in 0..conditions.len() {
                    let (start, end) = in_list(&conditions, i);
                    self.without(m::MATCH_ARM_REMOVAL, node, start, end);
                }
            } else {
                let start = arm.start_byte();
                let rest = &self.source[arm.end_byte()..body.end_byte()];
                let comma = rest.len() - rest.trim_start().len();
                let end = arm.end_byte() + if rest.trim_start().starts_with(',') { comma + 1 } else { 0 };
                self.without(m::MATCH_ARM_REMOVAL, node, start, end);
            }
        }
    }

    /// `case 1: case 2: f();` without one of its values.
    fn php_switch(&mut self, node: Node<'a>) {
        let Some(body) = node.child_by_field_name("body") else {
            return;
        };
        let mut after_empty = false;
        for case in self.children(body) {
            let mut cursor = case.walk();
            let label = case.children(&mut cursor).find(|c| matches!(c.kind(), ":" | ";"));
            let value = case.child_by_field_name("value");
            let is_empty = self.children(case).iter().all(|c| Some(*c) == value);
            if let Some(label) = label.filter(|_| is_empty || after_empty) {
                self.without(m::SHARED_CASE_REMOVAL, node, case.start_byte(), label.end_byte());
            }

            after_empty = is_empty;
        }
    }

    fn php_try(&mut self, node: Node<'a>) {
        let parts = self.children(node);
        let catches: Vec<Node<'a>> = parts.iter().copied().filter(|p| p.kind() == "catch_clause").collect();
        for &catch in &catches {
            let types = catch.child_by_field_name("type").map_or(Vec::new(), |t| self.children(t));
            if types.len() > 1 {
                for i in 0..types.len() {
                    let (start, end) = in_list(&types, i);
                    self.without(m::CATCH_TYPE_REMOVAL, node, start, end);
                }
            }

            let does_something = catch.child_by_field_name("body").is_some_and(|b| !self.children(b).is_empty());
            if catches.len() > 1 && does_something {
                self.without(m::CATCH_REMOVAL, node, catch.start_byte(), catch.end_byte());
            }
        }

        let Some(finally) = parts.iter().copied().find(|p| p.kind() == "finally_clause") else {
            return;
        };
        let Some(body) = finally.child_by_field_name("body").filter(|b| !self.children(*b).is_empty()) else {
            return;
        };
        if !catches.is_empty() && self.in_function {
            self.add(m::FINALLY_REMOVAL, SiteKind::Stmt, body, finally, String::new(), String::new());
        }

        if !is_unique(node) {
            let inside = |block: Node<'a>| &self.source[block.start_byte() + 1..block.end_byte() - 1];
            let start = match (catches.is_empty(), node.child_by_field_name("body")) {
                (true, Some(tried)) => inside(tried),
                _ => &self.source[node.start_byte()..finally.start_byte()],
            };
            let code = format!("{start}\n{}", inside(body));
            let replacement = inside(body).trim().to_string();
            self.rewritten(m::FINALLY_UNWRAP, node, finally.start_byte(), finally.end_byte(), code, replacement);
        }
    }

    /// `trim(x)` to `x`.
    pub(super) fn php_unwrap(&mut self, node: Node<'a>) {
        let Some((_, which)) = self.called(node).and_then(|name| m::UNWRAPPED.iter().find(|(f, _)| *f == name)) else {
            return;
        };
        let arguments = self.placed_arguments(node);
        let places: Vec<usize> = match which {
            m::Unwrapped::At(places) => places.to_vec(),
            m::Unwrapped::From(first) => (*first..arguments.len()).collect(),
            m::Unwrapped::Before(callbacks) => (0..arguments.len().saturating_sub(*callbacks)).collect(),
        };
        if places.iter().any(|at| *at >= arguments.len()) {
            return;
        }

        for at in places {
            self.expr(m::UNWRAP, node, self.operand(arguments[at]));
        }
    }

    // Functions

    /// Visits a function: the default values of its parameters, then its body.
    pub(super) fn php_body(&mut self, node: Node<'a>, body: Node<'a>) {
        let kind = if body.kind() == "compound_statement" { SiteKind::Enter } else { SiteKind::EnterArrow };
        self.entries.push(((body.start_byte(), body.end_byte()), kind));
        let saved = self.constant.take();
        self.php_defaults(node);
        self.visit(body);
        self.constant = saved;
        self.entries.pop();
    }

    /// The mutants of values that must be constant expressions: those of parameters and of static variables. `body` is
    /// where the function starts, which tells the tests that call it.
    pub(super) fn php_constant(&mut self, value: Node<'a>) {
        let Some(&(entry, kind)) = self.entries.last() else {
            return;
        };
        let site = self.site_at(kind, entry);
        let saved = self.constant.replace(site);
        self.visit(value);
        self.constant = saved;
    }

    fn php_defaults(&mut self, node: Node<'a>) {
        let parameters = node.child_by_field_name("parameters").map_or(Vec::new(), |p| self.children(p));
        for value in parameters.iter().filter_map(|p| p.child_by_field_name("default_value")) {
            self.php_constant(value);
        }
    }

    /// What is in the braces of `"a {$b->c(1)}"`: only the arguments of calls, and `1` of `{$b[1]}`, stand alone.
    pub(super) fn php_text(&mut self, node: Node<'a>) {
        let mut in_braces = false;
        let mut cursor = node.walk();
        for child in node.children(&mut cursor) {
            match child.kind() {
                "{" => in_braces = true,
                "}" => in_braces = false,
                "heredoc_body" => self.php_text(child),
                _ if in_braces => self.php_in_text(child),
                _ => {}
            }
        }
    }

    fn php_in_text(&mut self, node: Node<'a>) {
        if node.kind().starts_with("nullsafe_member_") {
            self.php_nullsafe(node);
        }

        let children = self.children(node);
        match node.kind() {
            "arguments" => self.visit_children(node),
            "subscript_expression" => {
                if let [object, index] = children[..] {
                    self.php_in_text(object);
                    self.visit(index);
                }
            }
            _ => children.into_iter().for_each(|c| self.php_in_text(c)),
        }
    }

    /// `public` to `protected` and `protected` to `private`. The method starts with a check of who called it.
    pub(super) fn php_visibility(&mut self, method: Node<'a>, body: Node<'a>) {
        let Some(class) = method.parent().and_then(|list| list.parent()) else {
            return;
        };
        let mut cursor = method.walk();
        let modifiers: Vec<Node<'a>> = method.named_children(&mut cursor).filter(|c| c.kind().ends_with("_modifier")).collect();
        let shown = modifiers.iter().copied().find(|c| c.kind() == "visibility_modifier");
        let visibility = shown.map_or("public".to_string(), |v| self.text(v).to_ascii_lowercase());
        let Some(name) = method.child_by_field_name("name") else {
            return;
        };
        let key = self.text(name).to_ascii_lowercase();
        // A generator runs only when someone asks for its first value: the check could not tell who called it.
        if yields(body) {
            return;
        }

        let ancestors = self.names.php.ancestors(&self.types, class.start_byte(), &key);
        if ancestors.calls_anything {
            return;
        }

        let mut words = class.walk();
        let is_final = modifiers.iter().any(|c| c.kind() == "final_modifier")
            || class.named_children(&mut words).any(|c| c.kind() == "final_modifier")
            || matches!(class.kind(), "enum_declaration" | "anonymous_class");
        let (id, to) = match visibility.as_str() {
            "public"
                if !MAGIC.contains(&key.as_str()) && matches!(ancestors, Ancestors { found: None | Some(Visibility::Protected), .. }) =>
            {
                (m::PUBLIC_TO_PROTECTED, "protected")
            }
            "protected"
                if !is_final && ancestors.found.is_none() && !self.names.php.is_overridden(&self.types, class.start_byte(), &key) =>
            {
                (m::PROTECTED_TO_PRIVATE, "private")
            }
            _ => return,
        };
        let taken = if self.names.php.taken.contains(&key) { ", true" } else { "" };
        let code = format!("\\mutate_net_hide(self::class, '{to}'{taken});");
        let (start, end, replacement) = match shown {
            Some(shown) => (shown.start_byte(), shown.end_byte(), to.to_string()),
            None => (name.start_byte(), name.end_byte(), format!("{to} {}", self.text(name))),
        };
        self.add_at(id, SiteKind::Enter, body, (start, end), code, replacement);
    }
}

/// Where item `i` of a list is, with one of the commas or bars around it.
fn in_list(items: &[Node], i: usize) -> (usize, usize) {
    match items.get(i + 1) {
        Some(next) => (items[i].start_byte(), next.start_byte()),
        None => (items[i - 1].end_byte(), items[i].end_byte()),
    }
}
