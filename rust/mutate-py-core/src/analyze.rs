//! Finds the mutants of one Python source file with tree-sitter. Nothing is reprinted: every mutant is a text
//! edit on the original source, and the instrumented file keeps the original's text around each mutant.

use std::collections::{HashMap, HashSet};

use sha2::{Digest, Sha256};
use tree_sitter::{Node, Parser};

use crate::mutators::{self as m};
use crate::reactive;

/// How a site holds its mutants in the instrumented code.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum SiteKind {
    /// An expression: `((mutant) if __mutate__(1) else (original))`.
    Expr,
    /// A statement alone on its line: `if __mutate__(1):` / `else:` blocks.
    Stmt,
    /// Text inserted at `start` (= `end`): the guard that removes a case.
    Insert,
    /// A case guard that removes its case: `(not __mutate__(1)) and (original)`.
    GuardRemoval,
    /// The runtime import (no mutants).
    Import,
    /// Copies of a case with a mutated pattern, inserted before it: `case 1 if __mutate__(1):` and its body.
    CaseCopy,
}

pub struct Site {
    pub kind: SiteKind,
    pub start: usize,
    pub end: usize,
    /// For a statement or case copy: the indentation of its line.
    pub indent: String,
    /// For a case's guard: the case copies whose mutants must also turn the original case off.
    pub linked: Option<usize>,
}

pub struct Mutation {
    pub id: &'static str,
    pub site: usize,
    /// The span the report shows (byte offsets in the source).
    pub start: usize,
    pub end: usize,
    /// The mutant's code: the expression or statement that replaces the site.
    pub code: String,
    pub original_text: String,
    pub replacement_text: String,
    pub key: String,
    /// Runs when the module is imported (module or class level, default values), not when a test calls it.
    pub is_static: bool,
}

/// A function defined at module or class level (not inside another function). Its body's mutants run through a
/// copy of the function, so the original keeps running at full speed when none of them is active.
pub struct Function {
    /// Where the definition starts: its first decorator, or `def` / `async def`.
    pub outer_start: usize,
    /// Where `def` / `async def` starts.
    pub def_start: usize,
    /// Just after the colon that ends the header.
    pub header_end: usize,
    /// The body block.
    pub body_start: usize,
    pub body_end: usize,
    /// The indentation of the `def` line.
    pub indent: String,
    pub is_async: bool,
    /// The parameters without defaults or annotations, as the copy declares them.
    pub parameters: String,
}

pub struct Analysis {
    pub source: String,
    pub sites: Vec<Site>,
    /// Sorted by position.
    pub mutations: Vec<Mutation>,
    /// Module- and class-level functions, sorted by position.
    pub functions: Vec<Function>,
}

/// The name of the switch the instrumented code calls; a dunder name, so class bodies do not mangle it.
pub const SWITCH: &str = "__mutate__";
pub const IMPORT: &str = "from __mutate_runtime__ import __mutate__, __mutate_hook__";
/// Registers a function's instrumented copy: `@__mutate_hook__(copy, (ids))` on the original.
pub const HOOK: &str = "__mutate_hook__";
/// Stands for the mutant's id in a case copy's code.
pub const ID: &str = "\u{0}id\u{0}";

pub fn analyze(
    source: &str,
    file_path: &str,
    enabled: &dyn Fn(&str) -> bool,
) -> Result<Analysis, String> {
    let mut parser = Parser::new();
    parser
        .set_language(&tree_sitter_python::LANGUAGE.into())
        .map_err(|e| e.to_string())?;
    let tree = parser.parse(source, None).ok_or("the parser gave up")?;
    let root = tree.root_node();
    if root.has_error() {
        let at = first_error(root).unwrap_or(root).start_position();
        return Err(format!("{}:{}: syntax error", at.row + 1, at.column + 1));
    }

    let pragma: HashSet<usize> = source
        .lines()
        .enumerate()
        .filter(|(_, l)| l.contains("pragma: no mutate"))
        .map(|(i, _)| i)
        .collect();
    let mut walker = Walker {
        source,
        file_path,
        enabled,
        pragma,
        sites: Vec::new(),
        site_index: HashMap::new(),
        mutations: Vec::new(),
        scopes: Vec::new(),
        path: Vec::new(),
        member: (0, 0),
        member_path: String::new(),
        functions: Vec::new(),
        reactive: reactive::Names::of(root, source),
    };

    let import = walker.import_position(root);
    let mut cursor = root.walk();
    for child in root.named_children(&mut cursor) {
        walker.member = (child.start_byte(), child.end_byte());
        walker.member_path.clear();
        walker.visit(child, false);
    }

    let Walker {
        mut sites,
        mut mutations,
        mut functions,
        ..
    } = walker;
    functions.sort_by_key(|f| f.outer_start);
    if !mutations.is_empty() {
        let (at, text) = match import {
            Some(at) => (at, format!("; {IMPORT}")),
            None => (0, format!("{IMPORT}\n")),
        };
        sites.push(Site {
            kind: SiteKind::Import,
            start: at,
            end: at,
            indent: text,
            linked: None,
        });
    }

    mutations.sort_by_key(|m| m.start);
    Ok(Analysis {
        source: source.to_string(),
        sites,
        mutations,
        functions,
    })
}

fn first_error(node: Node) -> Option<Node> {
    if node.is_error() || node.is_missing() {
        return Some(node);
    }

    let mut cursor = node.walk();
    node.children(&mut cursor).find_map(first_error)
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum Scope {
    Function,
    Class,
}

struct Walker<'a> {
    source: &'a str,
    file_path: &'a str,
    enabled: &'a dyn Fn(&str) -> bool,
    /// 0-based lines with a `pragma: no mutate` comment.
    pragma: HashSet<usize>,
    sites: Vec<Site>,
    site_index: HashMap<(usize, usize, SiteKind), usize>,
    mutations: Vec<Mutation>,
    scopes: Vec<Scope>,
    path: Vec<String>,
    /// The enclosing function (or top-level statement) and its path, for the mutant keys.
    member: (usize, usize),
    member_path: String,
    functions: Vec<Function>,
    /// What the file calls RxPY by.
    reactive: reactive::Names,
}

impl<'a> Walker<'a> {
    fn text(&self, node: Node) -> &'a str {
        &self.source[node.start_byte()..node.end_byte()]
    }

    fn in_function(&self) -> bool {
        self.scopes.last() == Some(&Scope::Function)
    }

    /// After the module docstring and `from __future__` imports, where the runtime import can follow on the same
    /// line; None when there are neither (the import goes on a new first line).
    fn import_position(&self, root: Node) -> Option<usize> {
        let mut at = None;
        let mut cursor = root.walk();
        for (i, child) in root
            .named_children(&mut cursor)
            .filter(|c| c.kind() != "comment")
            .enumerate()
        {
            let docstring = i == 0 && is_docstring(child);
            if docstring || child.kind() == "future_import_statement" {
                at = Some(child.end_byte());
            } else {
                break;
            }
        }

        at
    }

    fn site(&mut self, kind: SiteKind, start: usize, end: usize, indent: String) -> usize {
        if let Some(&s) = self.site_index.get(&(start, end, kind)) {
            return s;
        }

        self.sites.push(Site {
            kind,
            start,
            end,
            indent,
            linked: None,
        });
        self.site_index
            .insert((start, end, kind), self.sites.len() - 1);
        self.sites.len() - 1
    }

    fn allowed(&self, id: &str, node: Node) -> bool {
        (self.enabled)(id) && !self.pragma.contains(&node.start_position().row)
    }

    /// Adds an expression mutant of `node`: `code` replaces the whole node.
    fn expr(&mut self, id: &'static str, node: Node, code: String) {
        if !self.allowed(id, node) {
            return;
        }

        let site = self.site(
            SiteKind::Expr,
            node.start_byte(),
            node.end_byte(),
            String::new(),
        );
        self.add(
            id,
            site,
            node.start_byte(),
            node.end_byte(),
            code.clone(),
            code,
        );
    }

    fn add(
        &mut self,
        id: &'static str,
        site: usize,
        start: usize,
        end: usize,
        code: String,
        replacement_text: String,
    ) {
        let original_text = self.source[start..end].to_string();
        let key = self.key(id, start, end, &code);
        let is_static = !self.scopes.contains(&Scope::Function);
        self.mutations.push(Mutation {
            id,
            site,
            start,
            end,
            code,
            original_text,
            replacement_text,
            key,
            is_static,
        });
    }

    /// A stable key: the file, the member's path and text (whitespace ignored), the mutator, the mutant's position
    /// in the member (non-whitespace characters before it) and its code.
    fn key(&self, id: &str, start: usize, end: usize, code: &str) -> String {
        let (member_start, member_end) = self.member;
        let solid = |text: &str| text.chars().filter(|c| !c.is_whitespace()).count();
        let content = collapse(&self.source[member_start..member_end]);
        let position = solid(&self.source[member_start..start.max(member_start)]).to_string();
        let length = solid(&self.source[start..end]).to_string();
        let mut hash = Sha256::new();
        for part in [
            self.file_path,
            &self.member_path,
            &content,
            id,
            &position,
            &length,
            code,
        ] {
            hash.update(format!("{}:{}", part.len(), part).as_bytes());
        }

        hex(&hash.finalize())[..32].to_string()
    }

    /// Replaces `token` inside `node` with `with`.
    fn swap(&self, node: Node, token: Node, with: &str) -> String {
        format!(
            "{}{}{}",
            &self.source[node.start_byte()..token.start_byte()],
            with,
            &self.source[token.end_byte()..node.end_byte()]
        )
    }

    fn children(&self, node: Node<'a>) -> Vec<Node<'a>> {
        let mut cursor = node.walk();
        node.named_children(&mut cursor)
            .filter(|c| c.kind() != "comment")
            .collect()
    }

    fn visit_children(&mut self, node: Node<'a>, store: bool) {
        for child in self.children(node) {
            self.visit(child, store);
        }
    }

    /// Visits the children of `node`; those in the fields `targets` are assignment targets.
    fn visit_fields(&mut self, node: Node<'a>, targets: &[&str]) {
        let mut cursor = node.walk();
        let mut kids = Vec::new();
        for (i, child) in node.children(&mut cursor).enumerate() {
            if child.is_named() && child.kind() != "comment" {
                let target = node
                    .field_name_for_child(i as u32)
                    .is_some_and(|f| targets.contains(&f));
                kids.push((child, target));
            }
        }

        for (child, target) in kids {
            self.visit(child, target);
        }
    }

    /// `store`: the node is (part of) an assignment target, so it is not an expression to replace.
    fn visit(&mut self, node: Node<'a>, store: bool) {
        match node.kind() {
            "comment"
            | "import_statement"
            | "import_from_statement"
            | "future_import_statement"
            | "global_statement"
            | "nonlocal_statement"
            | "type_alias_statement"
            | "decorator"
            | "type"
            | "type_parameter"
            | "case_pattern"
            | "pass_statement"
            | "print_statement"
            | "exec_statement"
            | "as_pattern_target"
            | "ellipsis"
            | "none"
            | "keyword_separator"
            | "positional_separator" => {}
            "function_definition" => self.function(node),
            "class_definition" => self.class(node),
            "decorated_definition" => {
                if let Some(definition) = node.child_by_field_name("definition") {
                    self.visit(definition, false);
                }
            }
            "if_statement" if self.is_main_guard(node) => {}
            "expression_statement" => self.statement(node),
            "assignment" => self.assignment(node),
            "for_statement" | "for_in_clause" => self.visit_fields(node, &["left"]),
            "named_expression" => {
                if let Some(value) = node.child_by_field_name("value") {
                    self.visit(value, false);
                }
            }
            "delete_statement" => self.visit_children(node, true),
            "break_statement" | "continue_statement" => self.jump(node),
            "match_statement" => self.match_statement(node),
            "keyword_argument" => {
                if let Some(value) = node.child_by_field_name("value") {
                    self.visit(value, false);
                }
            }
            "lambda" => self.lambda(node),
            "parameters" | "lambda_parameters" => self.parameters(node),
            "string" | "concatenated_string" if !store => self.string(node),
            "integer" | "float" if !store => self.number(node),
            "true" | "false" if !store => {
                let (id, to) = if node.kind() == "true" {
                    (m::TRUE_TO_FALSE, "False")
                } else {
                    (m::FALSE_TO_TRUE, "True")
                };
                self.expr(id, node, to.to_string());
            }
            "identifier" => {
                if !store && self.text(node) == "deepcopy" {
                    self.expr(m::DEEPCOPY, node, "copy".to_string());
                }
            }
            "attribute" => {
                if let Some(object) = node.child_by_field_name("object") {
                    self.visit(object, false);
                }

                if let Some(attribute) = node.child_by_field_name("attribute")
                    && !store
                    && self.text(attribute) == "deepcopy"
                {
                    let code = self.swap(node, attribute, "copy");
                    self.expr(m::DEEPCOPY, node, code);
                }
            }
            "subscript" => self.visit_children(node, false),
            "binary_operator" | "boolean_operator" => self.binary(node),
            "comparison_operator" => self.comparison(node),
            "not_operator" => {
                if let Some(argument) = node.child_by_field_name("argument") {
                    self.expr(m::NOT_REMOVAL, node, self.text(argument).to_string());
                    self.visit(argument, false);
                }
            }
            "unary_operator" => self.unary(node),
            "conditional_expression" => self.conditional(node),
            "call" => self.call(node),
            _ => self.visit_children(node, store),
        }
    }

    fn function(&mut self, node: Node<'a>) {
        let name = node
            .child_by_field_name("name")
            .map_or("", |n| self.text(n))
            .to_string();
        // Defaults run where the function is defined.
        if let Some(parameters) = node.child_by_field_name("parameters") {
            self.visit(parameters, false);
        }

        if self.scopes.iter().all(|s| *s == Scope::Class)
            && let Some(function) = self.trampoline(node)
        {
            self.functions.push(function);
        }

        let saved = (self.member, std::mem::take(&mut self.member_path));
        self.path.push(name);
        self.member = (node.start_byte(), node.end_byte());
        self.member_path = self.path.join(".");
        self.scopes.push(Scope::Function);
        if let Some(body) = node.child_by_field_name("body") {
            self.visit(body, false);
        }

        self.scopes.pop();
        self.path.pop();
        (self.member, self.member_path) = saved;
    }

    /// The parts of a module- or class-level function its instrumented copy needs.
    fn trampoline(&self, node: Node<'a>) -> Option<Function> {
        let body = node.child_by_field_name("body")?;
        let parameters = node.child_by_field_name("parameters")?;
        let mut cursor = node.walk();
        let colon = node
            .children(&mut cursor)
            .filter(|c| c.kind() == ":" && c.end_byte() <= body.start_byte())
            .last()?;
        let outer = match node.parent() {
            Some(parent) if parent.kind() == "decorated_definition" => parent,
            _ => node,
        };
        let line_start = self.source[..outer.start_byte()]
            .rfind('\n')
            .map_or(0, |i| i + 1);
        let indent = &self.source[line_start..outer.start_byte()];
        // Only a definition that starts its line: the copy goes on the lines before it.
        if !indent.chars().all(|c| c == ' ' || c == '\t') {
            return None;
        }

        let mut names = Vec::new();
        for parameter in self.children(parameters) {
            let name = match parameter.kind() {
                "identifier" => self.text(parameter).to_string(),
                "keyword_separator" => "*".to_string(),
                "positional_separator" => "/".to_string(),
                "list_splat_pattern" | "dictionary_splat_pattern" => {
                    self.text(parameter).to_string()
                }
                "default_parameter" => self
                    .text(parameter.child_by_field_name("name")?)
                    .to_string(),
                "typed_parameter" | "typed_default_parameter" => {
                    let inner = parameter
                        .child_by_field_name("name")
                        .or_else(|| parameter.named_child(0))?;
                    self.text(inner).to_string()
                }
                _ => return None,
            };
            names.push(name);
        }

        Some(Function {
            outer_start: outer.start_byte(),
            def_start: node.start_byte(),
            header_end: colon.end_byte(),
            body_start: body.start_byte(),
            body_end: body.end_byte(),
            indent: indent.to_string(),
            is_async: self.text(node).starts_with("async"),
            parameters: names.join(", "),
        })
    }

    fn class(&mut self, node: Node<'a>) {
        let name = node
            .child_by_field_name("name")
            .map_or("", |n| self.text(n))
            .to_string();
        if let Some(bases) = node.child_by_field_name("superclasses") {
            self.visit(bases, false);
        }

        self.path.push(name);
        self.scopes.push(Scope::Class);
        if let Some(body) = node.child_by_field_name("body") {
            self.visit(body, false);
        }

        self.scopes.pop();
        self.path.pop();
    }

    fn parameters(&mut self, node: Node<'a>) {
        for parameter in self.children(node) {
            if !matches!(
                parameter.kind(),
                "default_parameter" | "typed_default_parameter"
            ) {
                continue;
            }

            // Like mutmut, only simple defaults: a mutated call could fail where the function is defined.
            if let Some(value) = parameter.child_by_field_name("value")
                && matches!(
                    value.kind(),
                    "identifier"
                        | "integer"
                        | "float"
                        | "string"
                        | "concatenated_string"
                        | "true"
                        | "false"
                )
            {
                self.visit(value, false);
            }
        }
    }

    /// `if __name__ == "__main__":` blocks do not run under the tests.
    fn is_main_guard(&self, node: Node) -> bool {
        node.child_by_field_name("condition").is_some_and(|c| {
            let text: String = self
                .text(c)
                .chars()
                .filter(|c| !c.is_whitespace())
                .collect();
            text == "__name__==\"__main__\"" || text == "__name__=='__main__'"
        })
    }

    fn statement(&mut self, node: Node<'a>) {
        let children = self.children(node);
        if is_docstring(node) {
            return;
        }

        if let [augmented] = children[..]
            && augmented.kind() == "augmented_assignment"
        {
            self.augmented(node, augmented);
            return;
        }

        self.visit_children(node, false);
    }

    fn assignment(&mut self, node: Node<'a>) {
        if let Some(left) = node.child_by_field_name("left") {
            // Module metadata (__all__, __version__, __slots__) is not behaviour.
            let name = self.text(left);
            if left.kind() == "identifier"
                && name.len() > 4
                && name.starts_with("__")
                && name.ends_with("__")
            {
                return;
            }

            self.visit(left, true);
        }

        let Some(right) = node.child_by_field_name("right") else {
            return;
        };
        if right.kind() != "assignment" {
            let value = if right.kind() == "none" {
                "\"\""
            } else {
                "None"
            };
            self.expr(m::VALUE_TO_NONE, right, value.to_string());
        }

        self.visit(right, false);
    }

    /// The indentation of a statement alone on its line(s), or None when other code shares its first or last
    /// line (the `if`/`else` block that holds its mutants needs lines of its own).
    fn alone(&self, node: Node) -> Option<String> {
        let start = node.start_byte();
        let line_start = self.source[..start].rfind('\n').map_or(0, |i| i + 1);
        let indent = &self.source[line_start..start];
        if !indent.chars().all(|c| c == ' ' || c == '\t') {
            return None;
        }

        let rest = &self.source[node.end_byte()..];
        let rest = rest[..rest.find('\n').unwrap_or(rest.len())].trim();
        (rest.is_empty() || rest.starts_with('#')).then(|| indent.to_string())
    }

    fn stmt(&mut self, id: &'static str, node: Node, code: String) {
        if !self.allowed(id, node) {
            return;
        }

        let Some(indent) = self.alone(node) else {
            return;
        };
        let site = self.site(SiteKind::Stmt, node.start_byte(), node.end_byte(), indent);
        self.add(
            id,
            site,
            node.start_byte(),
            node.end_byte(),
            code.clone(),
            code,
        );
    }

    fn augmented(&mut self, statement: Node<'a>, node: Node<'a>) {
        if let Some(operator) = node.child_by_field_name("operator") {
            let op = self.text(operator);
            for &(_, id, to) in m::AUGMENTED.iter().filter(|(from, _, _)| *from == op) {
                let code = self.swap(statement, operator, to);
                self.stmt(id, statement, code);
            }

            let code = self.swap(statement, operator, "=");
            self.stmt(m::TO_PLAIN, statement, code);
        }

        self.visit_fields(node, &["left"]);
    }

    fn jump(&mut self, node: Node) {
        if node.kind() == "break_statement" {
            if self.in_function() {
                self.stmt(m::BREAK_TO_RETURN, node, "return".to_string());
            }

            self.stmt(m::BREAK_TO_CONTINUE, node, "continue".to_string());
        } else {
            self.stmt(m::CONTINUE_TO_BREAK, node, "break".to_string());
        }
    }

    fn match_statement(&mut self, node: Node<'a>) {
        if let Some(subject) = node.child_by_field_name("subject") {
            self.visit(subject, false);
        }

        let Some(body) = node.child_by_field_name("body") else {
            return;
        };
        let cases: Vec<Node> = self
            .children(body)
            .into_iter()
            .filter(|c| c.kind() == "case_clause")
            .collect();
        for &case in &cases {
            let guard_clause = case.child_by_field_name("guard");
            let guard = guard_clause.and_then(|g| self.children(g).into_iter().next());
            let mut cursor = case.walk();
            let colon = case.children(&mut cursor).find(|c| c.kind() == ":");
            if let Some(colon) = colon {
                self.case_mutants(case, guard_clause, guard, colon, cases.len() > 1);
            }

            if let Some(guard) = guard {
                self.visit(guard, false);
            }

            if let Some(consequence) = case.child_by_field_name("consequence") {
                self.visit(consequence, false);
            }
        }
    }

    /// Removing the case (a guard that turns it off), and mutating the literals of its pattern (a copy of the
    /// case with the mutated pattern, placed before it, while the guard turns the original off).
    fn case_mutants(
        &mut self,
        case: Node<'a>,
        guard_clause: Option<Node<'a>>,
        guard: Option<Node<'a>>,
        colon: Node<'a>,
        removable: bool,
    ) {
        let header = self.source[case.start_byte()..colon.start_byte()].trim_end();
        let pattern_end = guard_clause.map_or(colon.start_byte(), |g| g.start_byte());
        let mut literals = Vec::new();
        let mut cursor = case.walk();
        let patterns: Vec<Node> = case
            .children(&mut cursor)
            .filter(|c| c.kind() == "case_pattern")
            .collect();
        for pattern in patterns {
            self.pattern_literals(pattern, &mut literals);
        }

        literals.retain(|(_, id, _)| self.allowed(id, case));
        let remove = removable && self.allowed(m::CASE_REMOVAL, case);
        if literals.is_empty() && !remove {
            return;
        }

        let off = match guard {
            Some(guard) => self.site(
                SiteKind::GuardRemoval,
                guard.start_byte(),
                guard.end_byte(),
                String::new(),
            ),
            None => self.site(
                SiteKind::Insert,
                colon.start_byte(),
                colon.start_byte(),
                String::new(),
            ),
        };
        if remove {
            let shown = match guard {
                Some(_) => format!("{header} and False:"),
                None => format!("{header} if False:"),
            };
            self.add(
                m::CASE_REMOVAL,
                off,
                case.start_byte(),
                colon.end_byte(),
                String::new(),
                shown,
            );
        }

        if literals.is_empty() {
            return;
        }

        let line_start = self.source[..case.start_byte()]
            .rfind('\n')
            .map_or(0, |i| i + 1);
        let indent = self.source[line_start..case.start_byte()].to_string();
        let copy = self.site(
            SiteKind::CaseCopy,
            case.start_byte(),
            case.start_byte(),
            indent,
        );
        self.sites[off].linked = Some(copy);
        let body = &self.source[colon.end_byte()..case.end_byte()];
        for (literal, id, value) in literals {
            let pattern = format!(
                "{}{}{}",
                &self.source[case.start_byte()..literal.start_byte()],
                value,
                self.source[literal.end_byte()..pattern_end].trim_end()
            );
            let condition = match guard {
                Some(guard) => format!("{SWITCH}({ID}) and ({})", self.text(guard)),
                None => format!("{SWITCH}({ID})"),
            };
            let code = format!("{pattern} if {condition}:{body}");
            let shown = match guard {
                Some(guard) => format!("{pattern} if {}:", self.text(guard)),
                None => format!("{pattern}:"),
            };
            self.add(id, copy, case.start_byte(), colon.end_byte(), code, shown);
        }
    }

    fn lambda(&mut self, node: Node<'a>) {
        if let Some(parameters) = node.child_by_field_name("parameters") {
            self.visit(parameters, false);
        }

        if let Some(body) = node.child_by_field_name("body") {
            let value = if body.kind() == "none" { "0" } else { "None" };
            self.expr(m::LAMBDA, body, value.to_string());
            self.scopes.push(Scope::Function);
            self.visit(body, false);
            self.scopes.pop();
        }
    }

    fn binary(&mut self, node: Node<'a>) {
        if let Some(operator) = node.child_by_field_name("operator") {
            let op = self.text(operator);
            for &(_, id, to) in m::BINARY.iter().filter(|(from, _, _)| *from == op) {
                let code = self.swap(node, operator, to);
                self.expr(id, node, code);
            }
        }

        self.visit_children(node, false);
    }

    fn comparison(&mut self, node: Node<'a>) {
        let mut cursor = node.walk();
        let operators: Vec<Node> = node
            .children_by_field_name("operators", &mut cursor)
            .collect();
        for operator in operators {
            let op: String = self
                .text(operator)
                .split_whitespace()
                .collect::<Vec<_>>()
                .join(" ");
            for &(_, id, to) in m::COMPARISON.iter().filter(|(from, _, _)| *from == op) {
                let code = self.swap(node, operator, to);
                self.expr(id, node, code);
            }
        }

        self.visit_children(node, false);
    }

    fn unary(&mut self, node: Node<'a>) {
        let (Some(operator), Some(argument)) = (
            node.child_by_field_name("operator"),
            node.child_by_field_name("argument"),
        ) else {
            self.visit_children(node, false);
            return;
        };
        match self.text(operator) {
            "-" => self.expr(m::MINUS_TO_PLUS, node, self.swap(node, operator, "+")),
            "+" => self.expr(m::PLUS_TO_MINUS, node, self.swap(node, operator, "-")),
            "~" => self.expr(m::INVERT_REMOVAL, node, self.text(argument).to_string()),
            _ => {}
        }

        self.visit(argument, false);
    }

    fn conditional(&mut self, node: Node<'a>) {
        let parts = self.children(node);
        if let [_, condition, _] = parts[..] {
            let text = self.text(condition);
            let code = self.swap(node, condition, &format!("({text}) and False"));
            self.expr(m::TERNARY_FALSE, node, code);
            let code = self.swap(node, condition, &format!("({text}) or True"));
            self.expr(m::TERNARY_TRUE, node, code);
        }

        self.visit_children(node, false);
    }

    fn number(&mut self, node: Node) {
        if let Some(value) = increment(self.text(node)) {
            self.expr(m::NUMBER, node, value);
        }
    }

    fn string(&mut self, node: Node<'a>) {
        let pieces = if node.kind() == "concatenated_string" {
            self.children(node)
        } else {
            vec![node]
        };
        for piece in pieces {
            let mut cursor = piece.walk();
            if piece.kind() != "string"
                || piece
                    .children(&mut cursor)
                    .any(|c| c.kind() == "interpolation")
            {
                continue;
            }

            let text = self.text(piece);
            let quote_at = text.find(['"', '\'']).unwrap_or(text.len());
            let prefix = &text[..quote_at];
            let body = &text[quote_at..];
            let lower = prefix.to_ascii_lowercase();
            if lower.contains('f')
                || lower.contains('t')
                || body.starts_with("\"\"\"")
                || body.starts_with("'''")
                || body.len() < 2
            {
                continue;
            }

            for (id, changed) in string_variants(prefix, body) {
                let code = self.swap(node, piece, &changed);
                self.expr(id, node, code);
            }
        }
    }

    /// The literals in a case pattern and what each can become.
    fn pattern_literals(&self, node: Node<'a>, out: &mut Vec<(Node<'a>, &'static str, String)>) {
        match node.kind() {
            "integer" | "float" => {
                if let Some(value) = increment(self.text(node)) {
                    out.push((node, m::NUMBER, value));
                }
            }
            "true" => out.push((node, m::TRUE_TO_FALSE, "False".to_string())),
            "false" => out.push((node, m::FALSE_TO_TRUE, "True".to_string())),
            "string" => {
                let mut cursor = node.walk();
                if node
                    .children(&mut cursor)
                    .any(|c| c.kind() == "interpolation")
                {
                    return;
                }

                let text = self.text(node);
                let quote_at = text.find(['"', '\'']).unwrap_or(text.len());
                let lower = text[..quote_at].to_ascii_lowercase();
                if !lower.contains('f') && !lower.contains('t') {
                    for (id, changed) in string_variants(&text[..quote_at], &text[quote_at..]) {
                        out.push((node, id, changed));
                    }
                }
            }
            _ => {
                for child in self.children(node) {
                    self.pattern_literals(child, out);
                }
            }
        }
    }

    fn call(&mut self, node: Node<'a>) {
        let (Some(function), Some(arguments)) = (
            node.child_by_field_name("function"),
            node.child_by_field_name("arguments"),
        ) else {
            self.visit_children(node, false);
            return;
        };
        let name = (function.kind() == "identifier").then(|| self.text(function));
        if !matches!(name, Some("len" | "isinstance")) {
            self.call_mutants(node, function, arguments);
        }

        if self.reactive.any() {
            self.reactive_mutants(node, function, arguments);
        }

        self.visit(function, false);
        self.visit(arguments, false);
    }

    /// Mutants of an RxPY operator, and of `observer.on_error(e)`.
    fn reactive_mutants(&mut self, node: Node<'a>, function: Node<'a>, arguments: Node<'a>) {
        let (object, name) = match function.kind() {
            "identifier" => (None, function),
            "attribute" => match (
                function.child_by_field_name("object"),
                function.child_by_field_name("attribute"),
            ) {
                (Some(object), Some(name)) => (Some(object), name),
                _ => return,
            },
            _ => return,
        };
        let items = self.children(arguments);
        let Some(operator) = self
            .reactive
            .operator(object.map(|o| self.text(o)), self.text(name))
        else {
            if object.is_some() && self.text(name) == "on_error" && items.len() == 1 {
                let code = format!(
                    "{}on_completed()",
                    &self.source[node.start_byte()..name.start_byte()]
                );
                self.expr(reactive::ERROR_TO_COMPLETED, node, code);
            }

            return;
        };
        let has_keyword = |keyword: &str| {
            items.iter().any(|a| {
                a.child_by_field_name("name")
                    .is_some_and(|n| self.text(n) == keyword)
            })
        };
        let fits = match operator.name.as_str() {
            // merge can also limit how many streams of a stream run at once.
            "merge" => !has_keyword("max_concurrent"),
            "take_while" => !has_keyword("inclusive"),
            "some" => !items.is_empty(),
            _ => true,
        };
        for (id, to) in reactive::swaps(&operator.name).filter(|_| fits) {
            let to = match &operator.module {
                Some(module) => format!("__import__('{module}', fromlist=['{to}']).{to}"),
                None => to.to_string(),
            };
            let code = match operator.name.as_str() {
                "replay" => format!(
                    "{}{to}()",
                    &self.source[node.start_byte()..name.start_byte()]
                ),
                _ => self.swap(node, name, &to),
            };
            self.expr(id, node, code);
        }

        if operator.removable
            && let Some(id) = reactive::removal(&operator.name)
        {
            self.expr(id, node, "lambda source: source".to_string());
        }
    }

    fn call_mutants(&mut self, node: Node<'a>, function: Node<'a>, arguments: Node<'a>) {
        struct Arg<'t> {
            text: &'t str,
            keyword: Option<&'t str>,
            star: bool,
            none: bool,
        }

        let items: Vec<Arg> = if arguments.kind() == "generator_expression" {
            vec![Arg {
                text: self.text(arguments),
                keyword: None,
                star: false,
                none: false,
            }]
        } else {
            self.children(arguments)
                .into_iter()
                .map(|a| match a.kind() {
                    "keyword_argument" => Arg {
                        text: self.text(a),
                        keyword: a.child_by_field_name("name").map(|n| self.text(n)),
                        star: false,
                        none: a
                            .child_by_field_name("value")
                            .is_some_and(|v| v.kind() == "none"),
                    },
                    "list_splat" | "dictionary_splat" | "parenthesized_list_splat" => Arg {
                        text: self.text(a),
                        keyword: None,
                        star: true,
                        none: false,
                    },
                    kind => Arg {
                        text: self.text(a),
                        keyword: None,
                        star: false,
                        none: kind == "none",
                    },
                })
                .collect()
        };
        let head = &self.source[node.start_byte()..arguments.start_byte()];
        let rebuild = |parts: Vec<String>| format!("{head}({})", parts.join(", "));

        for (i, arg) in items.iter().enumerate() {
            if arg.star || arg.none {
                continue;
            }

            let replaced = match arg.keyword {
                Some(keyword) => format!("{keyword}=None"),
                None => "None".to_string(),
            };
            let parts = items
                .iter()
                .enumerate()
                .map(|(j, a)| {
                    if i == j {
                        replaced.clone()
                    } else {
                        a.text.to_string()
                    }
                })
                .collect();
            self.expr(m::ARG_TO_NONE, node, rebuild(parts));
        }

        if items.len() > 1 {
            for i in 0..items.len() {
                let parts = items
                    .iter()
                    .enumerate()
                    .filter(|(j, _)| *j != i)
                    .map(|(_, a)| a.text.to_string())
                    .collect();
                self.expr(m::ARG_REMOVAL, node, rebuild(parts));
            }
        }

        if function.kind() == "identifier" && self.text(function) == "dict" {
            for (i, arg) in items.iter().enumerate() {
                let Some(keyword) = arg.keyword else { break };
                let changed = format!("{keyword}XX{}", &arg.text[keyword.len()..]);
                let parts = items
                    .iter()
                    .enumerate()
                    .map(|(j, a)| {
                        if i == j {
                            changed.clone()
                        } else {
                            a.text.to_string()
                        }
                    })
                    .collect();
                self.expr(m::DICT_KEYWORD, node, rebuild(parts));
            }
        }

        if function.kind() == "attribute"
            && let Some(attribute) = function.child_by_field_name("attribute")
        {
            let method = self.text(attribute);
            for &(from, id, to) in m::METHODS.iter().filter(|(from, _, _)| *from == method) {
                // split and rsplit differ only with a limit.
                if matches!(from, "split" | "rsplit")
                    && !(items.len() == 2 || items.iter().any(|a| a.keyword == Some("maxsplit")))
                {
                    continue;
                }

                let code = self.swap(node, attribute, to);
                self.expr(id, node, code);
            }
        }
    }
}

/// The string literal variants (prefix and quoted body of one literal): wrapped in XX, lower and upper case.
/// Triple-quoted strings are left alone (mostly documentation).
fn string_variants(prefix: &str, body: &str) -> Vec<(&'static str, String)> {
    if body.starts_with("\"\"\"") || body.starts_with("\'\'\'") || body.len() < 2 {
        return Vec::new();
    }

    let (quote, content) = (&body[..1], &body[1..body.len() - 1]);
    let raw = prefix.to_ascii_lowercase().contains('r');
    [
        (m::STRING_WRAP, format!("XX{content}XX")),
        (m::STRING_LOWER, change_case(content, raw, false)),
        (m::STRING_UPPER, change_case(content, raw, true)),
    ]
    .into_iter()
    .filter(|(_, changed)| changed != content)
    .map(|(id, changed)| (id, format!("{prefix}{quote}{changed}{quote}")))
    .collect()
}

/// A string statement (a docstring, or a string that does nothing).
fn is_docstring(node: Node) -> bool {
    if node.kind() != "expression_statement" {
        return false;
    }

    let mut cursor = node.walk();
    let children: Vec<Node> = node
        .named_children(&mut cursor)
        .filter(|c| c.kind() != "comment")
        .collect();
    matches!(children[..], [only] if matches!(only.kind(), "string" | "concatenated_string"))
}

/// The literal one more than `text` (an int, float or imaginary literal), as Python would write it.
pub fn increment(text: &str) -> Option<String> {
    let clean: String = text
        .chars()
        .filter(|&c| c != '_')
        .collect::<String>()
        .to_ascii_lowercase();
    if let Some(imaginary) = clean.strip_suffix('j') {
        let value: f64 = imaginary.parse().ok()?;
        let next = value + 1.0;
        return next
            .is_finite()
            .then(|| format!("{}j", python_float(next).trim_end_matches(".0")));
    }

    for (prefix, radix) in [("0x", 16), ("0o", 8), ("0b", 2)] {
        if let Some(digits) = clean.strip_prefix(prefix) {
            return u128::from_str_radix(digits, radix)
                .ok()?
                .checked_add(1)
                .map(|v| v.to_string());
        }
    }

    if clean.chars().all(|c| c.is_ascii_digit()) {
        return Some(increment_decimal(clean.trim_start_matches('0')));
    }

    let value: f64 = clean.parse().ok()?;
    let next = value + 1.0;
    next.is_finite().then(|| python_float(next))
}

fn increment_decimal(digits: &str) -> String {
    let mut bytes: Vec<u8> = if digits.is_empty() {
        vec![b'0']
    } else {
        digits.bytes().collect()
    };
    let mut i = bytes.len();
    loop {
        if i == 0 {
            bytes.insert(0, b'1');
            break;
        }

        i -= 1;
        if bytes[i] == b'9' {
            bytes[i] = b'0';
        } else {
            bytes[i] += 1;
            break;
        }
    }

    String::from_utf8(bytes).unwrap_or_default()
}

fn python_float(value: f64) -> String {
    let text = format!("{value:?}");
    if text.contains(['.', 'e', 'E']) {
        text
    } else {
        format!("{text}.0")
    }
}

/// Changes the case of a string literal's text, leaving escape sequences as they are.
pub fn change_case(content: &str, raw: bool, upper: bool) -> String {
    let mut out = String::with_capacity(content.len());
    let chars: Vec<char> = content.chars().collect();
    let mut i = 0;
    while i < chars.len() {
        let c = chars[i];
        if c == '\\' {
            let keep = if raw || i + 1 >= chars.len() {
                2
            } else {
                let hex = |n: usize| {
                    i + 2 + n <= chars.len()
                        && chars[i + 2..i + 2 + n]
                            .iter()
                            .all(|c| c.is_ascii_hexdigit())
                };
                match chars[i + 1] {
                    'x' if hex(2) => 4,
                    'u' if hex(4) => 6,
                    'U' if hex(8) => 10,
                    'N' if chars.get(i + 2) == Some(&'{') => chars[i..]
                        .iter()
                        .position(|&c| c == '}')
                        .map_or(2, |p| p + 1),
                    _ => 2,
                }
            };
            let end = (i + keep).min(chars.len());
            out.extend(&chars[i..end]);
            i = end;
            continue;
        }

        if upper {
            out.extend(c.to_uppercase());
        } else {
            out.extend(c.to_lowercase());
        }

        i += 1;
    }

    out
}

fn collapse(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn found(source: &str) -> Vec<(&'static str, String)> {
        let analysis = analyze(source, "m.py", &|_| true).unwrap();
        analysis
            .mutations
            .iter()
            .map(|m| (m.id, m.code.clone()))
            .collect()
    }

    fn ids(source: &str) -> Vec<&'static str> {
        found(source).into_iter().map(|(id, _)| id).collect()
    }

    #[test]
    fn swaps_operators() {
        assert_eq!(
            found("def f(a, b):\n    return a + b > 0\n"),
            vec![
                ("rel.gt-to-ge", "a + b >= 0".to_string()),
                ("rel.gt-to-le", "a + b <= 0".to_string()),
                ("arith.plus-to-minus", "a - b".to_string()),
                ("number.increment", "1".to_string()),
            ]
        );
    }

    #[test]
    fn swaps_keyword_operators() {
        let found = found("def f(a, b):\n    return a is not b and a not in b\n");
        let codes: Vec<&str> = found.iter().map(|(_, c)| c.as_str()).collect();
        assert!(codes.contains(&"a is not b or a not in b"));
        assert!(codes.contains(&"a is b"));
        assert!(codes.contains(&"a in b"));
    }

    #[test]
    fn mutates_calls_like_mutmut() {
        let found = found("def f(s):\n    return s.lower().split(',', 1)\n");
        let codes: Vec<&str> = found.iter().map(|(_, c)| c.as_str()).collect();
        assert!(codes.contains(&"s.lower().split(None, 1)"));
        assert!(codes.contains(&"s.lower().split(1)"));
        assert!(codes.contains(&"s.lower().rsplit(',', 1)"));
        assert!(codes.contains(&"s.upper()"));
        assert!(codes.contains(&"'XX,XX'"));
        assert!(
            !codes.contains(&"','"),
            "a lower-cased comma is the same comma"
        );
    }

    #[test]
    fn mutates_rxpy_operators() {
        let rx = |source: &str| -> Vec<(&'static str, String)> {
            found(source)
                .into_iter()
                .filter(|(id, _)| id.starts_with("rx."))
                .collect()
        };
        let import = "from reactivex import operators as ops\n";
        assert_eq!(
            rx(&format!("{import}a.pipe(ops.take(2))\n")),
            [
                ("rx.take-to-skip", "ops.skip(2)".to_string()),
                ("rx.remove-take", "lambda source: source".to_string())
            ]
        );
        assert_eq!(
            rx("import reactivex as rx\nrx.concat(a, b)\n"),
            [("rx.concat-to-merge", "rx.merge(a, b)".to_string())]
        );
        assert_eq!(
            rx("import rx.operators\na.pipe(rx.operators.scan(f))\n"),
            [("rx.scan-to-reduce", "rx.operators.reduce(f)".to_string())]
        );
        assert_eq!(
            rx("from reactivex.operators import max as most\na.pipe(most())\n"),
            [(
                "rx.max-to-min",
                "__import__('reactivex.operators', fromlist=['min']).min()".to_string()
            )]
        );
        assert_eq!(
            rx(&format!("{import}subject.on_error(e)\n")),
            [(
                "rx.error-to-completed",
                "subject.on_completed()".to_string()
            )]
        );
        assert_eq!(
            rx(&format!(
                "{import}a.pipe(ops.merge(max_concurrent=2), ops.replay(buffer_size=1))\n"
            )),
            [("rx.replay-to-publish", "ops.publish()".to_string())]
        );
        assert_eq!(
            rx("import itertools as ops\nops.take(2)\nsubject.on_error(e)\nfilter(a, b)\n"),
            []
        );
    }

    #[test]
    fn leaves_docstrings_annotations_and_main_alone() {
        let source = "\"\"\"Doc.\"\"\"\n__all__ = [\"f\"]\nx: \"int\" = 1\n\ndef f(a: int = abs(-1)) -> \"str\":\n    \"doc\"\n    return a\n\nif __name__ == \"__main__\":\n    f(2)\n";
        assert_eq!(
            ids(source),
            vec!["assign.value-to-none", "number.increment"]
        );
    }

    #[test]
    fn statements_need_their_own_line() {
        let source = "def f(xs):\n    n = 0\n    for x in xs:\n        n += x\n        if n > 9: break\n    for x in xs:\n        break\n    return n\n";
        let ids = ids(source);
        assert!(ids.contains(&"assign.add-to-sub") && ids.contains(&"assign.to-plain"));
        assert_eq!(
            ids.iter().filter(|i| **i == "loop.break-to-return").count(),
            1
        );
    }

    #[test]
    fn marks_import_time_code() {
        let analysis = analyze(
            "X = 1\n\nclass A:\n    y = 2\n\n    def f(self):\n        return 3\n",
            "m.py",
            &|_| true,
        )
        .unwrap();
        let statics: Vec<bool> = analysis
            .mutations
            .iter()
            .filter(|m| m.id == "number.increment")
            .map(|m| m.is_static)
            .collect();
        assert_eq!(statics, vec![true, true, false]);
    }

    #[test]
    fn numbers_and_strings() {
        assert_eq!(increment("0x1f").as_deref(), Some("32"));
        assert_eq!(increment("1_000").as_deref(), Some("1001"));
        assert_eq!(
            increment("99999999999999999999999999999999999999999").as_deref(),
            Some("100000000000000000000000000000000000000000")
        );
        assert_eq!(increment("1.5e3").as_deref(), Some("1501.0"));
        assert_eq!(increment("2j").as_deref(), Some("3j"));
        assert_eq!(increment("1e999"), None);
        assert_eq!(
            change_case("Ab\\x0A\\N{DASH}\\n", false, true),
            "AB\\x0A\\N{DASH}\\n"
        );
        assert_eq!(change_case("A\\D", true, false), "a\\D");
    }

    #[test]
    fn keys_ignore_code_elsewhere() {
        let key = |source: &str| {
            analyze(source, "m.py", &|_| true)
                .unwrap()
                .mutations
                .iter()
                .find(|m| m.id == "arith.plus-to-minus")
                .unwrap()
                .key
                .clone()
        };
        assert_eq!(
            key("def f(a):\n    return a + 1\n"),
            key("def g():\n    pass\n\ndef f(a):\n    return a + 1\n")
        );
        assert_ne!(
            key("def f(a):\n    return a + 1\n"),
            key("def f(a):\n    return a + 2\n")
        );
    }
}
