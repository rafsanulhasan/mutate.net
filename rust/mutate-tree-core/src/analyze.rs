//! Finds the mutants of one source file with tree-sitter. Nothing is reprinted: every mutant is a text edit on the
//! original source, and the instrumented file keeps the original's text around each mutant.
//!
//! The trees have no types, so some mutants do not compile (`-` on two Java strings). The compiler finds those, and
//! mutate.net leaves them out. What must not happen is that a mutant breaks code outside itself: constant
//! expressions, pattern variables and declarations are left alone for that reason.

mod php;

use std::collections::{HashMap, HashSet};

use sha2::{Digest, Sha256};
use tree_sitter::{Node, Parser};

use crate::language::Language;
use crate::mutators::{self as m};
use crate::php_types::{self, FileTypes};
use crate::project::Names;
use crate::reactive;

/// How a site holds its mutants in the instrumented code. `on(1)` stands for the language's switch.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum SiteKind {
    /// An expression: `(on(1) ? (mutant) : (original))`.
    Expr,
    /// A Java expression whose value nothing uses, in a place that takes no statement (the update of a `for`): the
    /// same, as the argument of `mutatenet.Switch.use`.
    Unused,
    /// A condition that is negated: `(on(1) == !(original))`.
    Negate,
    /// A statement: `{ if (on(1)) { mutant } else { original } }`.
    Stmt,
    /// A return: `{ if (on(1)) { mutant } original }`, so that the compiler still sees the original end the function.
    Return,
    /// PHP, a constant expression: `(\MutateNetMutant1::ON ? (mutant) : (original))`, with a constant that is set when PHP
    /// first needs it. Its mutants are reached where the function starts: at their `entry`.
    Constant,
    /// The body of a PHP function: `{ if (on(1)) { mutant } original }`.
    Enter,
    /// The body of a PHP arrow function, for mutants of its parameters.
    EnterArrow,
}

pub struct Site {
    pub kind: SiteKind,
    pub start: usize,
    pub end: usize,
    /// The enclosing function, or the outermost declaration (byte offsets).
    pub member: (usize, usize),
}

pub struct Mutation {
    pub id: &'static str,
    pub site: usize,
    /// The span the report shows (byte offsets in the source).
    pub start: usize,
    pub end: usize,
    /// The code that replaces the site; empty for a removed statement and a negated condition.
    pub code: String,
    pub original_text: String,
    pub replacement_text: String,
    pub key: String,
    /// The site that tells when a mutant in a constant expression is reached.
    pub entry: Option<usize>,
    /// Runs once per process (when a class or file is loaded), not each time a test calls it.
    pub is_static: bool,
}

pub struct Analysis {
    pub language: Language,
    pub source: String,
    /// Outer sites come before the sites they hold.
    pub sites: Vec<Site>,
    /// Sorted by position.
    pub mutations: Vec<Mutation>,
}

pub fn analyze(
    language: Language,
    source: &str,
    file_path: &str,
    enabled: &dyn Fn(&str) -> bool,
    names: &Names,
) -> Result<Analysis, String> {
    let mut parser = Parser::new();
    parser.set_language(&language.grammar()).map_err(|e| e.to_string())?;
    let tree = parser.parse(source, None).ok_or("the parser gave up")?;
    let ignored = source.lines().enumerate().filter(|(_, l)| l.contains("mutate.net ignore")).map(|(i, _)| i).collect();
    let mut walker = Walker {
        language,
        source,
        file_path,
        enabled,
        ignored,
        sites: Vec::new(),
        site_index: HashMap::new(),
        mutations: Vec::new(),
        functions: Vec::new(),
        jumps: vec![Jump::None],
        path: Vec::new(),
        member: (0, 0),
        in_function: false,
        is_static: false,
        names,
        reactive: reactive::used(language, source),
        types: FileTypes::new(),
        entries: Vec::new(),
        constant: None,
    };
    if language == Language::Php {
        walker.types = php_types::scan(tree.root_node(), source).0;
    }

    walker.visit(tree.root_node());
    let Walker { mut sites, mut mutations, .. } = walker;

    let mut order: Vec<usize> = (0..sites.len()).collect();
    order.sort_by_key(|&s| (sites[s].start, std::cmp::Reverse(sites[s].end), sites[s].kind == SiteKind::Expr));
    let mut position = vec![0; sites.len()];
    for (at, &s) in order.iter().enumerate() {
        position[s] = at;
    }

    let mut numbered: Vec<(usize, Site)> = sites.drain(..).enumerate().map(|(i, s)| (position[i], s)).collect();
    numbered.sort_by_key(|(at, _)| *at);
    for mutation in &mut mutations {
        mutation.site = position[mutation.site];
        mutation.entry = mutation.entry.map(|entry| position[entry]);
    }

    mutations.sort_by_key(|m| m.start);
    Ok(Analysis { language, source: source.to_string(), sites: numbered.into_iter().map(|(_, s)| s).collect(), mutations })
}

/// What `break` and `continue` leave.
#[derive(Clone, Copy, PartialEq, Eq)]
enum Jump {
    None,
    Loop,
    /// A Java loop without an end of its own (`while (true)`): the compiler knows that nothing after it runs.
    Endless,
    Switch,
}

/// The values a function's returns can be replaced by: (mutator, code).
type Returns = Vec<(&'static str, &'static str)>;

struct Walker<'a> {
    language: Language,
    source: &'a str,
    file_path: &'a str,
    enabled: &'a dyn Fn(&str) -> bool,
    /// 0-based lines with a `mutate.net ignore` comment.
    ignored: HashSet<usize>,
    sites: Vec<Site>,
    site_index: HashMap<(usize, usize, SiteKind), usize>,
    mutations: Vec<Mutation>,
    functions: Vec<Returns>,
    jumps: Vec<Jump>,
    path: Vec<String>,
    member: (usize, usize),
    in_function: bool,
    is_static: bool,
    names: &'a Names,
    /// True when the file uses a library of reactive streams.
    reactive: bool,
    /// PHP: the classes of this file.
    types: FileTypes,
    /// PHP: the bodies of the functions around, and how they tell that they are entered.
    entries: Vec<((usize, usize), SiteKind)>,
    /// PHP: inside a constant expression, the site that tells when its function is called.
    constant: Option<usize>,
}

impl<'a> Walker<'a> {
    fn text(&self, node: Node) -> &'a str {
        &self.source[node.start_byte()..node.end_byte()]
    }

    fn children(&self, node: Node<'a>) -> Vec<Node<'a>> {
        let mut cursor = node.walk();
        node.named_children(&mut cursor).filter(|c| !c.kind().ends_with("comment")).collect()
    }

    fn visit_children(&mut self, node: Node<'a>) {
        for child in self.children(node) {
            self.visit(child);
        }
    }

    fn site_at(&mut self, kind: SiteKind, key: (usize, usize)) -> usize {
        let key = (key.0, key.1, kind);
        if let Some(&s) = self.site_index.get(&key) {
            return s;
        }

        self.sites.push(Site { kind, start: key.0, end: key.1, member: self.member });
        self.site_index.insert(key, self.sites.len() - 1);
        self.sites.len() - 1
    }

    /// Adds a mutant whose site is `at` and whose reported change is `shown` to `replacement`.
    fn add(&mut self, id: &'static str, kind: SiteKind, at: Node, shown: Node, code: String, replacement: String) {
        self.add_at(id, kind, at, (shown.start_byte(), shown.end_byte()), code, replacement);
    }

    /// The same with the reported change anywhere in the source.
    fn add_at(&mut self, id: &'static str, kind: SiteKind, at: Node, shown: (usize, usize), code: String, replacement: String) {
        let (start, end) = shown;
        let is_ignored = || !self.ignored.is_empty() && self.ignored.contains(&self.source[..start].matches('\n').count());
        if !(self.enabled)(id) || at.has_error() || is_ignored() {
            return;
        }

        let (kind, code) = match (self.constant, kind) {
            (None, _) => (kind, code),
            (Some(_), SiteKind::Expr) => (SiteKind::Constant, code),
            (Some(_), SiteKind::Negate) => (SiteKind::Constant, replacement.clone()),
            _ => return,
        };
        let site = self.site_at(kind, (at.start_byte(), at.end_byte()));
        let key = self.key(id, start, end, &replacement);
        self.mutations.push(Mutation {
            id,
            site,
            start,
            end,
            code,
            original_text: self.source[start..end].to_string(),
            replacement_text: replacement,
            key,
            entry: self.constant,
            is_static: self.is_static,
        });
    }

    /// Adds a mutant that replaces the expression `node` with `code`.
    fn expr(&mut self, id: &'static str, node: Node<'a>, code: String) {
        // A Java pattern variable is in scope after `x instanceof T t && ...` only while that is no operand of `?:`.
        if self.language == Language::Java && has_pattern(node) {
            return;
        }

        if self.language == Language::Php && self.is_by_reference(node) {
            return;
        }

        self.add(id, SiteKind::Expr, node, node, code.clone(), code);
    }

    /// A stable key: the file, the member's path and text (whitespace ignored), the mutator, the mutant's position
    /// in the member (non-whitespace characters before it) and its code.
    fn key(&self, id: &str, start: usize, end: usize, code: &str) -> String {
        let (member_start, member_end) = self.member;
        let solid = |text: &str| text.chars().filter(|c| !c.is_whitespace()).collect::<String>();
        let count = |text: &str| text.chars().filter(|c| !c.is_whitespace()).count().to_string();
        let mut hash = Sha256::new();
        for part in [
            self.file_path,
            &self.path.join("."),
            &solid(&self.source[member_start..member_end]),
            id,
            &count(&self.source[member_start..start.max(member_start)]),
            &count(&self.source[start..end]),
            code,
        ] {
            hash.update(format!("{}:{}", part.len(), part).as_bytes());
        }

        hash.finalize().iter().take(16).map(|b| format!("{b:02x}")).collect()
    }

    /// `node` with its child `token` written as `with`.
    fn swap(&self, node: Node, token: Node, with: &str) -> String {
        format!("{}{with}{}", &self.source[node.start_byte()..token.start_byte()], &self.source[token.end_byte()..node.end_byte()])
    }

    fn visit(&mut self, node: Node<'a>) {
        if node.is_error() || node.is_missing() {
            return;
        }

        if self.language == Language::Php {
            match node.kind() {
                "encapsed_string" | "heredoc" => self.php_text(node),
                "static_variable_declaration" if self.in_function => {
                    if let Some(value) = node.child_by_field_name("value") {
                        self.php_constant(value);
                    }
                }
                _ => {}
            }
        }

        if self.is_skipped(node) {
            return;
        }

        if self.language == Language::Php {
            self.php(node);
        }

        match node.kind() {
            // Types and functions
            "class_declaration"
            | "interface_declaration"
            | "enum_declaration"
            | "record_declaration"
            | "trait_declaration"
            | "class_specifier"
            | "struct_specifier"
            | "namespace_definition" => self.named(node),
            "method_declaration" | "constructor_declaration" | "compact_constructor_declaration" | "function_definition" => {
                self.function(node)
            }
            "lambda_expression" | "anonymous_function" | "arrow_function" => self.lambda(node),
            "static_initializer" => self.once_per_process(node),
            "field_declaration" if self.language == Language::Java => {
                if self.has_modifier(node, "static") || self.in_interface(node) {
                    self.once_per_process(node);
                } else {
                    self.outside_function(node);
                }
            }
            "enum_constant" => self.once_per_process(node),

            // Statements
            "expression_statement" => self.statement(node),
            "return_statement" => self.return_statement(node),
            "for_statement" | "while_statement" | "do_statement" | "enhanced_for_statement" | "for_range_loop" | "foreach_statement" => {
                self.looped(node)
            }
            "switch_statement" | "switch_expression" => {
                self.jumps.push(Jump::Switch);
                self.visit_children(node);
                self.jumps.pop();
            }
            "if_statement" | "else_if_clause" => {
                self.condition(node);
                self.visit_children(node);
            }
            "break_statement" | "continue_statement" => self.jump(node),

            // Expressions
            "binary_expression" => self.binary(node),
            "unary_expression" | "unary_op_expression" => self.unary(node),
            "assignment_expression" | "augmented_assignment_expression" => self.assignment(node),
            "update_expression" => self.update(node),
            "ternary_expression" | "conditional_expression" => {
                self.condition(node);
                self.visit_children(node);
            }
            "true" | "false" | "boolean" => self.boolean(node),
            "integer" => self.integer(node),
            "cast_expression" => self.cast(node),
            "method_invocation" | "call_expression" | "function_call_expression" => {
                self.call(node);
                self.reactive(node);
                self.visit_children(node);
            }
            "member_call_expression" | "nullsafe_member_call_expression" => {
                self.reactive(node);
                self.visit_children(node);
            }
            _ => self.visit_children(node),
        }
    }

    /// Code that must stay a constant, runs only while compiling, or is no code at all.
    fn is_skipped(&self, node: Node<'a>) -> bool {
        match self.language {
            Language::Java => matches!(
                node.kind(),
                "annotation"
                    | "marker_annotation"
                    | "annotation_type_declaration"
                    | "switch_label"
                    | "assert_statement"
                    | "import_declaration"
                    | "package_declaration"
                    | "module_declaration"
            ),
            Language::C | Language::Cpp => match node.kind() {
                "sizeof_expression"
                | "alignof_expression"
                | "offsetof_expression"
                | "static_assert_declaration"
                | "template_argument_list"
                | "template_parameter_list"
                | "attribute_declaration"
                | "attribute_specifier"
                | "ms_declspec_modifier"
                | "enumerator"
                | "bitfield_clause"
                | "decltype"
                | "noexcept"
                | "requires_clause"
                | "requires_expression"
                | "concept_definition"
                | "alias_declaration"
                | "using_declaration"
                | "type_definition"
                | "type_descriptor"
                | "gnu_asm_expression"
                | "asm_statement"
                | "preproc_include"
                | "preproc_def"
                | "preproc_function_def"
                | "preproc_call"
                | "preproc_defined"
                | "parameter_list"
                | "subscript_designator"
                | "macro_type_specifier" => true,
                "function_definition" => self.has_specifier(node, "consteval"),
                "declaration" => self.has_specifier(node, "constexpr") || self.has_specifier(node, "constinit") || self.is_constant(node),
                "call_expression" => node
                    .child_by_field_name("function")
                    .is_some_and(|f| matches!(self.text(f), "assert" | "static_assert" | "_Static_assert")),
                // The size of an array, the value of a case and the condition of an #if.
                _ => node.parent().is_some_and(|parent| {
                    let is = |field| parent.child_by_field_name(field) == Some(node);
                    match parent.kind() {
                        "array_declarator" | "abstract_array_declarator" => is("size"),
                        "case_statement" => is("value"),
                        "preproc_if" | "preproc_elif" => is("condition"),
                        _ => false,
                    }
                }),
            },
            Language::Php => match node.kind() {
                "const_declaration"
                | "property_declaration"
                | "enum_case"
                | "attribute_list"
                | "declare_statement"
                | "formal_parameters"
                | "static_variable_declaration"
                | "encapsed_string"
                | "heredoc"
                | "nowdoc"
                | "shell_command_expression"
                | "list_literal"
                | "namespace_use_declaration"
                | "use_declaration" => true,
                "function_call_expression" => node.child_by_field_name("function").is_some_and(|f| self.text(f) == "assert"),
                _ => false,
            },
        }
    }

    /// C and C++: true for a declaration outside a function (its value may be needed while compiling), a `static`
    /// local in C, and a `const` made of literals only.
    fn is_constant(&self, node: Node<'a>) -> bool {
        if !self.in_function {
            return true;
        }

        if self.language == Language::C && self.has_specifier(node, "static") {
            return true;
        }

        self.has_specifier(node, "const") && !has_kind(node, &["identifier", "field_identifier", "this"], true)
    }

    fn has_specifier(&self, node: Node<'a>, word: &str) -> bool {
        let mut cursor = node.walk();
        node.children(&mut cursor).any(|c| matches!(c.kind(), "type_qualifier" | "storage_class_specifier") && self.text(c) == word)
    }

    /// Java: `static`, `final` and the like.
    fn has_modifier(&self, node: Node<'a>, word: &str) -> bool {
        let mut cursor = node.walk();
        node.children(&mut cursor)
            .filter(|c| c.kind() == "modifiers")
            .any(|c| c.children(&mut c.walk()).any(|modifier| modifier.kind() == word))
    }

    fn in_interface(&self, node: Node<'a>) -> bool {
        node.parent().is_some_and(|p| p.kind() == "interface_body")
    }

    fn named(&mut self, node: Node<'a>) {
        let name = node.child_by_field_name("name").map_or("", |n| self.text(n)).to_string();
        self.path.push(name);
        self.visit_children(node);
        self.path.pop();
    }

    fn function(&mut self, node: Node<'a>) {
        let Some(body) = node.child_by_field_name("body") else {
            return;
        };
        let name = node.child_by_field_name("name").or_else(|| node.child_by_field_name("declarator").and_then(function_name));
        self.path.push(name.map_or("", |n| self.text(n)).to_string());
        let returns = self.returns_of(node);
        // C++ member initializers are outside the body.
        let initializers = self.children(node).into_iter().find(|c| c.kind() == "field_initializer_list");
        self.enter(node, returns, |walker| {
            if let Some(initializers) = initializers {
                walker.visit(initializers);
            }

            if walker.language == Language::Php {
                if node.kind() == "method_declaration" {
                    walker.php_visibility(node, body);
                }

                walker.php_body(node, body);
            } else {
                walker.visit(body);
            }
        });
        self.path.pop();
    }

    /// Visits code of the function `node`, whose text is the member of the mutants in it.
    fn enter(&mut self, node: Node<'a>, returns: Returns, visit: impl FnOnce(&mut Self)) {
        let saved = (self.member, self.in_function, self.is_static);
        if !self.in_function {
            self.member = (node.start_byte(), node.end_byte());
        }

        self.in_function = true;
        self.is_static = false;
        self.functions.push(returns);
        self.jumps.push(Jump::None);
        visit(self);
        self.jumps.pop();
        self.functions.pop();
        (self.member, self.in_function, self.is_static) = saved;
    }

    fn lambda(&mut self, node: Node<'a>) {
        let Some(body) = node.child_by_field_name("body") else {
            return;
        };
        let returns = if self.language == Language::Php { self.returns_of(node) } else { Vec::new() };
        self.enter(node, returns, |walker| {
            // `x -> i++` may be for its effect or for its value; only what is inside is certain.
            if walker.language == Language::Java && matches!(body.kind(), "update_expression" | "assignment_expression") {
                walker.visit_children(body);
            } else if walker.language == Language::Php {
                walker.php_body(node, body);
            } else {
                walker.visit(body);
            }
        });
    }

    fn outside_function(&mut self, node: Node<'a>) {
        let saved = self.member;
        self.member = (node.start_byte(), node.end_byte());
        self.visit_children(node);
        self.member = saved;
    }

    fn once_per_process(&mut self, node: Node<'a>) {
        let saved = self.is_static;
        self.is_static = true;
        self.outside_function(node);
        self.is_static = saved;
    }

    fn statement(&mut self, node: Node<'a>) {
        // PHP code outside any function runs when its file is included, or is a script no test includes.
        if self.language == Language::Php && !self.in_function {
            let saved = (self.is_static, self.member);
            self.is_static = true;
            self.member = (node.start_byte(), node.end_byte());
            self.visit_children(node);
            (self.is_static, self.member) = saved;
            return;
        }

        let Some(expression) = self.children(node).first().copied() else {
            return;
        };

        // An assertion, or `_Static_assert` outside a function, which looks like a call.
        if self.is_skipped(expression) || (self.language.is_c_family() && !self.in_function) {
            return;
        }

        // `case X -> f();` of a Java switch can be a value.
        let removable = !node.parent().is_some_and(|p| p.kind() == "switch_rule");
        match expression.kind() {
            "method_invocation"
            | "call_expression"
            | "function_call_expression"
            | "member_call_expression"
            | "nullsafe_member_call_expression"
            | "scoped_call_expression"
                if removable && !self.is_free(expression) && !self.is_macro(expression) =>
            {
                self.add(m::CALL_REMOVAL, SiteKind::Stmt, node, node, String::new(), String::new());
                self.visit_children(node);
            }
            "throw_expression" => {
                self.add(m::THROW_REMOVAL, SiteKind::Stmt, node, node, String::new(), String::new());
                self.visit_children(node);
            }
            // Java takes no `?:` as a statement.
            "assignment_expression" | "update_expression" if self.language == Language::Java => {
                if removable {
                    for (id, code) in self.changes(expression) {
                        self.add(id, SiteKind::Stmt, node, expression, format!("{code};"), code);
                    }
                }

                self.visit_children(expression);
            }
            // `a << b;` writes to a stream: a shift nobody reads would be no use.
            "binary_expression" if self.language == Language::Cpp => self.stream(expression),
            _ => self.visit_children(node),
        }
    }

    /// C: without `free` a program does the same, only with more memory.
    fn is_free(&self, call: Node<'a>) -> bool {
        self.language.is_c_family() && call.child_by_field_name("function").is_some_and(|f| matches!(self.text(f), "free" | "std::free"))
    }

    /// A call of an all-capitals name is most likely a macro, whose use as a statement can be anything.
    fn is_macro(&self, call: Node<'a>) -> bool {
        self.language.is_c_family()
            && call.child_by_field_name("function").is_some_and(|f| {
                let name = self.text(f);
                name.len() > 1 && !name.chars().any(|c| c.is_ascii_lowercase())
            })
    }

    /// The operands of `a << b << c`, without its operators.
    fn stream(&mut self, node: Node<'a>) {
        if node.kind() == "binary_expression" && self.operator(node).is_some_and(|o| matches!(self.text(o), "<<" | ">>")) {
            for child in self.children(node) {
                self.stream(child);
            }
        } else {
            self.visit(node);
        }
    }

    /// True when `<<` or `>>` works on a stream rather than on numbers.
    fn is_stream(&self, node: Node<'a>) -> bool {
        let mut left = node;
        while left.kind() == "binary_expression" && self.operator(left).is_some_and(|o| matches!(self.text(o), "<<" | ">>")) {
            if left
                .child_by_field_name("right")
                .is_some_and(|r| matches!(r.kind(), "string_literal" | "raw_string_literal" | "char_literal"))
            {
                return true;
            }

            let Some(next) = left.child_by_field_name("left") else {
                break;
            };
            left = next;
        }

        let name = self.text(left).to_ascii_lowercase();
        name.contains("stream")
            || matches!(
                name.as_str(),
                "os" | "is"
                    | "out"
                    | "in"
                    | "ss"
                    | "oss"
                    | "iss"
                    | "std::cout"
                    | "std::cerr"
                    | "std::clog"
                    | "std::cin"
                    | "cout"
                    | "cerr"
                    | "clog"
                    | "cin"
            )
    }

    fn return_statement(&mut self, node: Node<'a>) {
        let value = self.children(node).first().copied();
        if let (Some(value), Some(returns)) = (value, self.functions.last().cloned()) {
            let text = self.text(value).trim();
            for (id, code) in returns {
                if text != code && !m::is_same_value(code, text) && !(code == "0" && self.names.zeros.contains(text)) {
                    self.add(id, SiteKind::Return, node, value, format!("return {code};"), code.to_string());
                }
            }
        }

        self.visit_children(node);
    }

    fn looped(&mut self, node: Node<'a>) {
        self.condition(node);
        if node.kind() == "foreach_statement" {
            self.foreach(node);
        }

        self.jumps.push(if self.language == Language::Java && self.is_endless(node) { Jump::Endless } else { Jump::Loop });
        let mut cursor = node.walk();
        let updates: HashSet<usize> = node.children_by_field_name("update", &mut cursor).map(|n| n.id()).collect();
        for child in self.children(node) {
            if self.language == Language::Java && updates.contains(&child.id()) {
                // The update of a Java `for` is an expression statement: no `?:`.
                for (id, code) in self.changes(child) {
                    self.add(id, SiteKind::Unused, child, child, code.clone(), code);
                }

                self.visit_children(child);
            } else {
                self.visit(child);
            }
        }

        self.jumps.pop();
    }

    fn is_endless(&self, node: Node<'a>) -> bool {
        match node.child_by_field_name("condition") {
            Some(condition) => self.text(condition).trim_matches(['(', ')', ' ']) == "true",
            None => node.kind() == "for_statement",
        }
    }

    /// PHP: `foreach ($x as $y)` over nothing. By reference it needs a variable.
    fn foreach(&mut self, node: Node<'a>) {
        let children = self.children(node);
        let [collection, target, ..] = children[..] else {
            return;
        };
        if !has_kind(target, &["by_ref"], false) && target.kind() != "by_ref" && self.text(collection) != "[]" {
            self.expr(m::FOREACH_EMPTY, collection, "[]".to_string());
        }
    }

    fn jump(&mut self, node: Node<'a>) {
        // With a label or a level it leaves another loop.
        if !self.children(node).is_empty() {
            return;
        }

        let is_break = node.kind() == "break_statement";
        if is_break && matches!(self.jumps.last(), Some(Jump::Loop | Jump::Endless)) {
            self.add(m::BREAK_TO_CONTINUE, SiteKind::Return, node, node, "continue;".to_string(), "continue;".to_string());
        } else if !is_break && self.jumps.last() == Some(&Jump::Loop) {
            self.add(m::CONTINUE_TO_BREAK, SiteKind::Return, node, node, "break;".to_string(), "break;".to_string());
        }
    }

    /// Negates a condition that has no operator to swap: `if (ready)`, `while (it.hasNext())`.
    fn condition(&mut self, node: Node<'a>) {
        let Some(mut condition) = node.child_by_field_name("condition") else {
            return;
        };
        // `$a ?: $b` has the condition for its value.
        if self.language == Language::Php && node.kind() == "conditional_expression" && node.child_by_field_name("body").is_none() {
            return;
        }

        while matches!(condition.kind(), "parenthesized_expression" | "condition_clause") {
            let inner = match condition.child_by_field_name("value") {
                Some(value) if condition.child_by_field_name("initializer").is_none() => value,
                Some(_) => return,
                None => match self.children(condition).first() {
                    Some(&inner) => inner,
                    None => return,
                },
            };
            condition = inner;
        }

        let has_own = match condition.kind() {
            "true" | "false" | "boolean" | "declaration" | "init_statement" | "comma_expression" | "sequence_expression" => true,
            "binary_expression" => self.operator(condition).is_some_and(|o| {
                matches!(self.text(o), "&&" | "||" | "==" | "!=" | "===" | "!==" | "<" | "<=" | ">" | ">=" | "and" | "or")
            }),
            "unary_expression" | "unary_op_expression" => self.text(condition).starts_with('!'),
            _ => false,
        };
        if !has_own && !(self.language == Language::Java && has_pattern(condition)) {
            let replacement = format!("!({})", self.text(condition));
            self.add(m::CONDITION_NEGATE, SiteKind::Negate, condition, condition, String::new(), replacement);
        }
    }

    fn operator(&self, node: Node<'a>) -> Option<Node<'a>> {
        node.child_by_field_name("operator")
    }

    fn binary(&mut self, node: Node<'a>) {
        let (Some(operator), Some(left), Some(right)) =
            (self.operator(node), node.child_by_field_name("left"), node.child_by_field_name("right"))
        else {
            self.visit_children(node);
            return;
        };
        let sign = self.text(operator);
        let skipped = match sign {
            "+" => is_text(left) || is_text(right) || self.is_text_sum(left),
            "<<" | ">>" => self.language == Language::Cpp && self.is_stream(node),
            _ => false,
        };
        if skipped && sign != "+" {
            self.stream(node);
            return;
        }

        if !skipped {
            for (_, to, id) in m::binary(self.language, sign) {
                self.expr(id, node, self.swap(node, operator, to));
            }
        }

        if self.language == Language::Php {
            let (a, b) = (self.text(left).to_string(), self.text(right).to_string());
            match sign {
                "." => {
                    self.expr(m::CONCAT_LEFT, node, b);
                    self.expr(m::CONCAT_RIGHT, node, a);
                }
                "??" => {
                    self.expr(m::COALESCE_LEFT, node, a);
                    self.expr(m::COALESCE_RIGHT, node, b);
                }
                "<=>" => self.expr(m::SPACESHIP, node, format!("({b}) <=> ({a})")),
                _ => {}
            }
        }

        self.visit(left);
        self.visit(right);
    }

    /// Java: `"a" + b + c` adds text all the way.
    fn is_text_sum(&self, node: Node<'a>) -> bool {
        node.kind() == "binary_expression"
            && self.operator(node).is_some_and(|o| self.text(o) == "+")
            && (node.child_by_field_name("right").is_some_and(is_text)
                || node.child_by_field_name("left").is_some_and(|left| is_text(left) || self.is_text_sum(left)))
    }

    fn unary(&mut self, node: Node<'a>) {
        let operand = node.child_by_field_name("operand").or_else(|| node.child_by_field_name("argument"));
        if let (Some(operator), Some(operand)) = (self.operator(node), operand) {
            let text = self.text(operand).to_string();
            match self.text(operator) {
                "-" => self.expr(m::NEGATE_REMOVAL, node, text),
                "~" => self.expr(m::BITWISE_NOT_REMOVAL, node, text),
                "!" | "not" => {
                    if self.language.is_c_family() {
                        // `!p` is an int or a bool; `p` can be a pointer or a class.
                        self.add(m::NOT_REMOVAL, SiteKind::Expr, node, node, format!("!!({text})"), text);
                    } else {
                        self.expr(m::NOT_REMOVAL, node, text);
                    }
                }
                _ => {}
            }
        }

        self.visit_children(node);
    }

    /// The mutants of an assignment or an increment: (mutator, code).
    fn changes(&self, node: Node<'a>) -> Vec<(&'static str, String)> {
        let mut changes = Vec::new();
        if node.kind() == "update_expression" {
            let mut cursor = node.walk();
            let token = node.children(&mut cursor).find(|c| matches!(c.kind(), "++" | "--"));
            if let Some(token) = token {
                changes.push(if token.kind() == "++" {
                    (m::INC_TO_DEC, self.swap(node, token, "--"))
                } else {
                    (m::DEC_TO_INC, self.swap(node, token, "++"))
                });
            }
        } else if let Some(operator) = self.operator(node) {
            let sign = self.text(operator);
            let adds_text = sign == "+=" && node.child_by_field_name("right").is_some_and(|r| is_text(r) || self.is_text_sum(r));
            if !adds_text {
                changes.extend(m::assign(self.language, sign).map(|(_, to, id)| (*id, self.swap(node, operator, to))));
            }

            if sign != "=" {
                changes.push((m::ASSIGN_TO_PLAIN, self.swap(node, operator, "=")));
            }
        }

        changes
    }

    fn assignment(&mut self, node: Node<'a>) {
        for (id, code) in self.changes(node) {
            self.expr(id, node, code);
        }

        self.visit_children(node);
    }

    fn update(&mut self, node: Node<'a>) {
        for (id, code) in self.changes(node) {
            self.expr(id, node, code);
        }

        self.visit_children(node);
    }

    fn boolean(&mut self, node: Node<'a>) {
        // `while (true)`: the compiler knows that nothing after it runs.
        let mut parent = node.parent();
        while let Some(p) = parent.filter(|p| matches!(p.kind(), "parenthesized_expression" | "condition_clause")) {
            parent = p.parent();
        }

        if parent.is_some_and(|p| matches!(p.kind(), "while_statement" | "do_statement" | "for_statement")) {
            return;
        }

        // `return true` has its own mutants when the function's type is known.
        if parent.is_some_and(|p| p.kind() == "return_statement")
            && self.functions.last().is_some_and(|returns| returns.iter().any(|(id, _)| *id == m::RETURN_TRUE))
        {
            return;
        }

        let is_true = self.text(node).eq_ignore_ascii_case("true");
        let (id, code) = if is_true { (m::TRUE_TO_FALSE, "false") } else { (m::FALSE_TO_TRUE, "true") };
        self.expr(id, node, code.to_string());
    }

    fn integer(&mut self, node: Node<'a>) {
        if self.language != Language::Php {
            return;
        }

        if let Some(value) = php_integer(self.text(node))
            && let Some(next) = value.checked_add(1)
        {
            self.expr(m::NUMBER, node, next.to_string());
        }
    }

    fn cast(&mut self, node: Node<'a>) {
        if self.language == Language::Php
            && let Some(value) = node.child_by_field_name("value")
        {
            self.expr(m::CAST_REMOVAL, node, self.text(value).to_string());
        }

        self.visit_children(node);
    }

    fn call(&mut self, node: Node<'a>) {
        let function = match self.language {
            Language::Java => {
                if node.child_by_field_name("object").is_none() {
                    return;
                }

                self.decimal(node);
                node.child_by_field_name("name")
            }
            _ => node.child_by_field_name("function"),
        };
        let Some(function) = function else {
            return;
        };
        let name = self.text(function).to_string();
        let swap = match (self.language, name.as_str()) {
            (Language::Java | Language::Php, "min") => Some((m::MIN_TO_MAX, "max")),
            (Language::Java | Language::Php, "max") => Some((m::MAX_TO_MIN, "min")),
            (Language::Cpp, "std::min") => Some((m::MIN_TO_MAX, "std::max")),
            (Language::Cpp, "std::max") => Some((m::MAX_TO_MIN, "std::min")),
            (Language::C, "fmin") => Some((m::MIN_TO_MAX, "fmax")),
            (Language::C, "fmax") => Some((m::MAX_TO_MIN, "fmin")),
            _ => None,
        };
        if let Some((id, to)) = swap {
            self.expr(id, node, self.swap(node, function, to));
        }

        if self.language == Language::Php {
            self.php_unwrap(node);
        }
    }

    /// Operators of RxJava, Reactor and RxPHP, `subscribe` with handlers for errors and the end, and `onError(e)`.
    fn reactive(&mut self, node: Node<'a>) {
        let (Some(object), Some(name), Some(arguments)) =
            (node.child_by_field_name("object"), node.child_by_field_name("name"), node.child_by_field_name("arguments"))
        else {
            return;
        };
        if !self.reactive || object.kind() == "super" {
            return;
        }

        let java = self.language == Language::Java;
        let method = self.text(name);
        let items = self.children(arguments);
        let is_function = |a: &Node| !java || matches!(a.kind(), "lambda_expression" | "method_reference");
        let last_is_function = items.last().is_some_and(is_function);
        let start = &self.source[node.start_byte()..name.start_byte()];

        let fits = match method {
            // Without a function at the end, Reactor's zip makes tuples, which combineLatest does not.
            "zip" | "combineLatest" => items.len() >= 2 && last_is_function,
            // Reactor's sample(Duration) has no debounce beside it.
            "sample" | "throttleFirst" | "throttleLast" | "throttleLatest" => items.len() >= 2,
            _ => true,
        };
        for (id, to) in reactive::swaps(self.language, method).filter(|_| fits) {
            let code = match method {
                "replay" | "cache" | "shareReplay" => format!("{start}{to}()"),
                _ => self.swap(node, name, to),
            };
            self.stream_mutant(id, node, code, false);
        }

        let is_type = java && object.kind() == "identifier" && self.text(object).starts_with(char::is_uppercase);
        if !is_type && let Some(id) = reactive::removal(self.language, method) {
            self.stream_mutant(id, node, self.text(object).to_string(), true);
        }

        match (method, items.as_slice()) {
            ("subscribe", [.., before, last]) if last_is_function => {
                let without_last = format!("{})", &self.source[node.start_byte()..before.end_byte()]);
                if items.len() == 2 {
                    self.stream_mutant(reactive::DROP_ERROR_HANDLER, node, without_last, false);
                } else if items.len() == 3 {
                    // RxJava takes no null here.
                    if !java {
                        self.stream_mutant(reactive::DROP_ERROR_HANDLER, node, self.swap(node, *before, "null"), false);
                    }

                    self.stream_mutant(reactive::DROP_COMPLETED_HANDLER, node, without_last, false);
                }
            }
            ("onError" | "tryEmitError" | "error", [_]) => {
                let to = match method {
                    "onError" if java => "onComplete",
                    "onError" => "onCompleted",
                    "tryEmitError" => "tryEmitComplete",
                    // Reactor's sink.error(e); log.error(e) is something else.
                    _ if java && self.text(object).to_ascii_lowercase().ends_with("sink") => "complete",
                    _ => return,
                };
                self.stream_mutant(reactive::ERROR_TO_COMPLETED, node, format!("{start}{to}()"), false);
            }
            _ => {}
        }
    }

    /// Adds a mutant of a call. Java takes no `?:` as a statement, nor for a method without a value.
    fn stream_mutant(&mut self, id: &'static str, node: Node<'a>, code: String, is_removal: bool) {
        let parent = node.parent().filter(|_| self.language == Language::Java);
        match parent.map(|p| (p, p.kind())) {
            Some((statement, "expression_statement")) => {
                if !is_removal && !statement.parent().is_some_and(|p| p.kind() == "switch_rule") {
                    self.add(id, SiteKind::Stmt, statement, node, format!("{code};"), code);
                }
            }
            Some((_, "lambda_expression" | "switch_rule")) if id == reactive::ERROR_TO_COMPLETED => {}
            _ => self.expr(id, node, code),
        }
    }

    /// Java: the arithmetic of BigDecimal and BigInteger, which is in methods. Without types, `add` can also be that of a
    /// collection, whose result is a boolean nobody reads or a condition.
    fn decimal(&mut self, node: Node<'a>) {
        let (Some(name), Some(arguments)) = (node.child_by_field_name("name"), node.child_by_field_name("arguments")) else {
            return;
        };
        let count = self.children(arguments).len();
        let unread = node.parent().is_some_and(|p| {
            matches!(
                p.kind(),
                "expression_statement" | "parenthesized_expression" | "unary_expression" | "lambda_expression" | "switch_rule"
            ) || (p.kind() == "binary_expression" && self.operator(p).is_some_and(|o| matches!(self.text(o), "&&" | "||")))
        });
        let swap = match (self.text(name), count) {
            ("add", 1 | 2) if !unread => (m::ADD_TO_SUBTRACT, "subtract"),
            ("subtract", 1 | 2) => (m::SUBTRACT_TO_ADD, "add"),
            ("multiply", 1) => (m::MULTIPLY_TO_DIVIDE, "divide"),
            ("divide", 1) => (m::DIVIDE_TO_MULTIPLY, "multiply"),
            _ => return,
        };
        self.expr(swap.0, node, self.swap(node, name, swap.1));
    }

    /// What the returns of a function can be replaced by, from its declared type.
    fn returns_of(&self, node: Node<'a>) -> Returns {
        match self.language {
            Language::Java => node.child_by_field_name("type").map_or(Vec::new(), |t| java_returns(self.text(t))),
            Language::Php => node.child_by_field_name("return_type").map_or(Vec::new(), |t| php_returns(self.text(t))),
            Language::C | Language::Cpp => {
                let Some(mut declarator) = node.child_by_field_name("declarator") else {
                    return Vec::new();
                };
                let mut pointer = false;
                while declarator.kind() != "function_declarator" {
                    match declarator.kind() {
                        "pointer_declarator" => pointer = true,
                        "reference_declarator" => return Vec::new(),
                        _ => {}
                    }

                    let next = declarator.child_by_field_name("declarator").or_else(|| declarator.named_child(0));
                    let Some(next) = next else {
                        return Vec::new();
                    };
                    declarator = next;
                }

                if pointer {
                    return vec![(m::RETURN_NULL, if self.language == Language::Cpp { "nullptr" } else { "((void *)0)" })];
                }

                let mut cursor = declarator.walk();
                let trailing = declarator.children(&mut cursor).find(|c| c.kind() == "trailing_return_type").and_then(|t| t.named_child(0));
                let Some(declared) = trailing.or_else(|| node.child_by_field_name("type")) else {
                    return Vec::new();
                };
                let declared = self.text(declared).trim();
                match self.names.scalars.contains(declared.rsplit("::").next().unwrap_or(declared)) {
                    true => vec![(m::RETURN_ZERO, "0")],
                    false => c_returns(self.language, declared),
                }
            }
        }
    }
}

const BOOLEANS: [(&str, &str); 2] = [(m::RETURN_TRUE, "true"), (m::RETURN_FALSE, "false")];

fn java_returns(declared: &str) -> Returns {
    let name = declared.split('<').next().unwrap_or(declared).trim().trim_start_matches("java.util.");
    if declared.ends_with(']') {
        return vec![(m::RETURN_NULL, "null")];
    }

    match name {
        "void" | "var" => vec![],
        "boolean" | "Boolean" => BOOLEANS.to_vec(),
        "int" | "long" | "short" | "byte" | "char" | "float" | "double" | "Integer" | "Short" | "Byte" => vec![(m::RETURN_ZERO, "0")],
        "Long" => vec![(m::RETURN_ZERO, "0L")],
        "Float" => vec![(m::RETURN_ZERO, "0f")],
        "Double" => vec![(m::RETURN_ZERO, "0d")],
        "String" | "CharSequence" => vec![(m::RETURN_EMPTY, "\"\"")],
        "List" | "Collection" | "Iterable" => vec![(m::RETURN_EMPTY, "java.util.Collections.emptyList()")],
        "Set" => vec![(m::RETURN_EMPTY, "java.util.Collections.emptySet()")],
        "Map" => vec![(m::RETURN_EMPTY, "java.util.Collections.emptyMap()")],
        "Optional" => vec![(m::RETURN_EMPTY, "java.util.Optional.empty()")],
        "Stream" => vec![(m::RETURN_EMPTY, "java.util.stream.Stream.empty()")],
        _ => vec![(m::RETURN_NULL, "null")],
    }
}

fn php_returns(declared: &str) -> Returns {
    let name = declared.trim().trim_start_matches('?').to_ascii_lowercase();
    let mut returns: Returns = match name.as_str() {
        "bool" => BOOLEANS.to_vec(),
        "int" => vec![(m::RETURN_ZERO, "0")],
        "float" => vec![(m::RETURN_ZERO, "0.0")],
        "string" => vec![(m::RETURN_EMPTY, "''")],
        "array" | "iterable" => vec![(m::RETURN_EMPTY, "[]")],
        _ => vec![],
    };
    if declared.trim().starts_with('?') || name.split('|').any(|t| t.trim() == "null") {
        returns.push((m::RETURN_NULL, "null"));
    }

    returns
}

/// The value of a PHP integer: decimal, hexadecimal, octal or binary, with or without `_`.
fn php_integer(text: &str) -> Option<i64> {
    let digits = text.replace('_', "").to_ascii_lowercase();
    let (digits, radix) = match digits.as_bytes() {
        [b'0', b'x', ..] => (&digits[2..], 16),
        [b'0', b'b', ..] => (&digits[2..], 2),
        [b'0', b'o', ..] => (&digits[2..], 8),
        [b'0', _, ..] => (&digits[1..], 8),
        _ => (&digits[..], 10),
    };
    i64::from_str_radix(digits, radix).ok()
}

/// True for the built-in integer types of C and C++, such as `unsigned long` and `int64_t`.
pub fn is_integer(name: &str) -> bool {
    let is_word = |word: &str| {
        matches!(word, "int" | "long" | "short" | "char" | "unsigned" | "signed")
            || ((word.starts_with("int") || word.starts_with("uint")) && word.ends_with("_t"))
    };
    !name.is_empty() && name.split_whitespace().all(is_word)
}

fn c_returns(language: Language, declared: &str) -> Returns {
    let name = declared.trim().trim_start_matches("::").trim_start_matches("std::");
    match name {
        "bool" => return if language == Language::Cpp { BOOLEANS.to_vec() } else { vec![(m::RETURN_TRUE, "1"), (m::RETURN_FALSE, "0")] },
        "_Bool" => return vec![(m::RETURN_TRUE, "1"), (m::RETURN_FALSE, "0")],
        "float" | "double" | "size_t" | "ssize_t" | "ptrdiff_t" => return vec![(m::RETURN_ZERO, "0")],
        _ => {}
    }

    if is_integer(name) {
        return vec![(m::RETURN_ZERO, "0")];
    }

    let container = name.split('<').next().unwrap_or(name);
    if language == Language::Cpp
        && matches!(
            container,
            "string" | "string_view" | "vector" | "map" | "set" | "unordered_map" | "unordered_set" | "optional" | "deque" | "list"
        )
        && (declared.contains("std::") || name.contains('<') || name == "string")
    {
        return vec![(m::RETURN_EMPTY, "{}")];
    }

    vec![]
}

/// The name in a C or C++ function's declarator.
fn function_name(mut declarator: Node) -> Option<Node> {
    while let Some(next) = declarator.child_by_field_name("declarator") {
        declarator = next;
    }

    Some(declarator)
}

fn is_text(node: Node) -> bool {
    matches!(node.kind(), "string_literal" | "raw_string_literal" | "concatenated_string" | "string" | "encapsed_string")
}

/// Java: true when `node` holds an `instanceof` that declares a variable (one inside a lambda stays there).
fn has_pattern(node: Node) -> bool {
    if node.kind() == "instanceof_expression"
        && (node.child_by_field_name("name").is_some() || node.child_by_field_name("pattern").is_some())
    {
        return true;
    }

    let mut cursor = node.walk();
    node.kind() != "lambda_expression" && node.named_children(&mut cursor).any(has_pattern)
}

/// True when something inside `node` is of one of the kinds; `values`: only look at the values a declaration gives.
fn has_kind(node: Node, kinds: &[&str], values: bool) -> bool {
    let mut cursor = node.walk();
    if values && node.kind() == "declaration" {
        return node
            .named_children(&mut cursor)
            .filter_map(|c| c.child_by_field_name("value"))
            .any(|v| kinds.contains(&v.kind()) || has_kind(v, kinds, false));
    }

    node.named_children(&mut cursor).any(|c| kinds.contains(&c.kind()) || has_kind(c, kinds, false))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::place::place;

    fn analyzed(language: Language, source: &str) -> Analysis {
        let names = Names {
            scalars: ["Amount".to_string(), "Status".to_string()].into(),
            zeros: ["STATUS_OK".to_string()].into(),
            ..Names::default()
        };
        analyze(language, source, "file", &|_| true, &names).unwrap()
    }

    /// The mutants as `id: original -> replacement`.
    fn mutants(language: Language, source: &str) -> Vec<String> {
        analyzed(language, source).mutations.iter().map(|m| format!("{}: {} -> {}", m.id, m.original_text, m.replacement_text)).collect()
    }

    fn java(body: &str) -> Vec<String> {
        mutants(Language::Java, &format!("class A {{ {body} }}"))
    }

    fn php(body: &str) -> Vec<String> {
        mutants(Language::Php, &format!("<?php function f($a, $b) {{ {body} }}"))
    }

    #[test]
    fn without_mutants_the_source_stays_as_it_is() {
        let source = "class A { int f(int a) { return a + 1; } }";
        let analysis = analyzed(Language::Java, source);
        let all: HashSet<u32> = (1..=analysis.mutations.len() as u32).collect();
        assert_eq!(source, place(&analysis, &|i| i as u32 + 1, &all).code);
    }

    #[test]
    fn mutants_of_one_place_share_a_site() {
        let placed = place(&analyzed(Language::Java, "class A { void f(int a) { g(a < 1); } }"), &|i| i as u32 + 1, &HashSet::new());
        assert_eq!(
            "class A { void f(int a) { { if (mutatenet.Switch.on(1)) {  } else { g((mutatenet.Switch.on(2) ? (a <= 1) : (mutatenet.Switch.on(3) ? (a >= 1) : (a < 1)))); } } } }",
            placed.code
        );
        for p in &placed.placed {
            assert!(p.site.0 <= p.code.0 && p.code.1 <= p.site.1, "code lies in its site");
        }
    }

    #[test]
    fn text_is_not_subtracted() {
        assert_eq!(java("void f(int a) { x = \"a\" + a + a; }"), Vec::<String>::new());
        assert_eq!(java("int x = a + b;"), ["arith.plus-to-minus: a + b -> a - b"]);
    }

    #[test]
    fn java_keeps_what_must_be_a_constant_or_in_scope() {
        assert!(java("@Size(max = 1 + 2) int f;").is_empty());
        assert!(java("void f(int a) { switch (a) { case 1 + 2: } }").is_empty());
        assert!(java("void f(Object a) { if (a instanceof String s && s.isEmpty()) { } }").is_empty());
        assert!(java("void f() { while (true) { if (x == null) { continue; } } }").iter().all(|m| !m.starts_with("loop.")));
    }

    #[test]
    fn java_decimals_have_mutants_and_collections_do_not() {
        assert_eq!(java("Object x = a.add(b);"), ["method.add-to-subtract: a.add(b) -> a.subtract(b)"]);
        assert_eq!(java("void f() { list.add(b); }"), ["statement.call-removal: list.add(b); -> "]);
        assert_eq!(java("Object x = a.divide(b, 2, UP);"), Vec::<String>::new());
    }

    #[test]
    fn returns_that_change_nothing_are_left_out() {
        assert_eq!(java("java.util.Optional<A> f() { return Optional.empty(); }"), Vec::<String>::new());
        assert_eq!(mutants(Language::C, "char *f(void) { return NULL; }"), Vec::<String>::new());
        assert_eq!(mutants(Language::C, "bool f(void) { return false; }"), ["return.to-true: false -> 1"]);
        assert_eq!(mutants(Language::Cpp, "std::optional<int> f() { return std::nullopt; }"), Vec::<String>::new());
        assert_eq!(mutants(Language::C, "Status f(void) { return STATUS_OK; }"), Vec::<String>::new());
        assert_eq!(mutants(Language::C, "Status f(void) { return BAD; }"), ["return.to-zero: BAD -> 0"]);
        assert_eq!(mutants(Language::C, "Amount f(Amount a) { return a; }"), ["return.to-zero: a -> 0"]);
    }

    #[test]
    fn c_keeps_what_the_compiler_needs() {
        for source in [
            "int limits[2 + 3];",
            "static const int a = 1 + 2;",
            "_Static_assert(sizeof(int) == 2 * 2, \"size\");",
            "void f(int a) { switch (a) { case 1 + 2: break; } }",
            "void f(int a) { assert(a > 0); }",
            "void f(char *a) { free(a); }",
            "void f(int a) { CHECK(a); }",
        ] {
            assert_eq!(mutants(Language::C, source), Vec::<String>::new(), "{source}");
        }

        assert_eq!(mutants(Language::Cpp, "void f() { out << a << 2; }"), Vec::<String>::new());
        assert_eq!(mutants(Language::Cpp, "constexpr int a = 1 + 2;"), Vec::<String>::new());
    }

    #[test]
    fn c_files_start_with_the_switch() {
        let placed = place(&analyzed(Language::C, "int f(int a) { return a; }"), &|i| i as u32 + 1, &HashSet::new());
        assert!(placed.code.starts_with(crate::language::C_PRELUDE));
        assert!(placed.code.ends_with("int f(int a) { { if (mutate_net_is(1)) { return 0; } return a; } }"));
    }

    #[test]
    fn php_short_conditions_keep_their_value() {
        assert_eq!(
            php("g($a ?: 'x');"),
            ["statement.call-removal: g($a ?: 'x'); -> ", "conditional.swap-branches: $a ?: 'x' -> $a ? 'x' : $a"]
        );
        assert_php(m::CONDITION_NEGATE, "g($a ? 1 : $b);", &[("$a", "!($a)")]);
    }

    #[test]
    fn an_argument_out_of_its_call_keeps_its_parentheses() {
        assert_php(m::UNWRAP, "return trim($a);", &[("trim($a)", "$a")]);
        assert_php(m::UNWRAP, "return trim($a ?: $b);", &[("trim($a ?: $b)", "($a ?: $b)")]);
    }

    #[test]
    fn php_reads_every_kind_of_integer() {
        for (text, next) in [("9", "10"), ("0755", "494"), ("0o17", "16"), ("1_000", "1001"), ("0x1F", "32"), ("0b11", "4"), ("0", "1")] {
            assert_php(m::NUMBER, &format!("return {text};"), &[(text, next)]);
        }
    }

    /// What the mutants of `id` turn `source` into: the original text and the text that takes its place.
    fn php_only(id: &str, source: &str) -> Vec<(String, String)> {
        let kinds = analyzed(Language::Php, source).mutations;
        kinds.iter().filter(|m| m.id == id).map(|m| (m.original_text.clone(), m.replacement_text.clone())).collect()
    }

    /// `php_only` for statements in a function; checks that `id` makes these mutants and no more.
    fn assert_php(id: &str, body: &str, expected: &[(&str, &str)]) {
        let found = php_only(id, &format!("<?php function f($a, $b) {{ {body} }}"));
        let expected: Vec<(String, String)> = expected.iter().map(|(a, b)| (a.to_string(), b.to_string())).collect();
        assert_eq!(found, expected, "{id} in {body}");
    }

    #[test]
    fn php_operators_have_the_mutants_of_infection() {
        assert_php(m::EQ_TO_ASSIGN, "g($a == 1);", &[("$a == 1", "$a = 1")]);
        assert_php(m::EQ_TO_ASSIGN, "g(h() == 1);", &[]);
        assert_php(m::WORD_AND_TO_OR, "g($a and $b);", &[("$a and $b", "$a or $b")]);
        assert_php(m::WORD_OR_TO_AND, "g($a or $b);", &[("$a or $b", "$a and $b")]);
        assert_php(m::LOGIC_NEGATE, "g($a && $b && $c);", &[("$a && $b && $c", "!($a && $b && $c)")]);
        assert_php(m::LOGIC_NEGATE, "g(!($a && $b));", &[]);
        assert_php(m::LOGIC_NEGATE_ALL, "g($a > 1 || !$b);", &[("$a > 1 || !$b", "!($a > 1) || $b")]);
        assert_php(m::LOGIC_NEGATE_OPERAND, "g($a && $b > 1);", &[("$a && $b > 1", "!$a && $b > 1")]);
        assert_php(m::INSTANCEOF_NEGATE, "$c = $a instanceof T;", &[("$a instanceof T", "!($a instanceof T)")]);
        assert_php(m::INSTANCEOF_NEGATE, "if ($a instanceof T) { g(); }", &[]);
        assert_php(m::INSTANCEOF_TO_TRUE, "g($a instanceof T);", &[("$a instanceof T", "true")]);
        assert_php(m::INSTANCEOF_TO_FALSE, "g($a instanceof T);", &[("$a instanceof T", "false")]);
        assert_php(m::CONCAT_SWAP, "g($a . $b);", &[("$a . $b", "$b . $a")]);
        assert_php(m::CONCAT_SWAP, "g($a . $a);", &[]);
        assert_php(m::COALESCE_SWAP, "g($a ?? $b);", &[("$a ?? $b", "$b ?? $a")]);
        assert_php(m::COALESCE_SWAP, "g($a ?? null);", &[]);
        assert_php(m::SWAP_BRANCHES, "g($a ?: $b);", &[("$a ?: $b", "$a ? $b : $a")]);
        assert_php(m::SWAP_BRANCHES, "g($a ? 1 : 2);", &[]);
        assert_php(m::CLONE_REMOVAL, "g(clone $a);", &[("clone $a", "$a")]);
        assert_php(m::THROW_TO_VALUE, "g($a ?? throw new E());", &[("throw new E()", "new E()")]);
        assert_php(m::THROW_TO_VALUE, "throw new E();", &[]);
    }

    #[test]
    fn php_values_have_the_mutants_of_infection() {
        assert_php(m::NUMBER_DECREMENT, "g(7);", &[("7", "6")]);
        assert_php(m::NUMBER_DECREMENT, "g($a < 7); $count = 0; g(count($a) === 0);", &[]);
        assert_php(m::NUMBER_NEGATE, "return 5;", &[("5", "-5")]);
        assert_php(m::NUMBER_NEGATE, "return 0;", &[]);
        assert_php(m::NUMBER_ZERO_ONE, "g(0.0, 1.0, 2.5);", &[("0.0", "1.0"), ("1.0", "0.0")]);
        assert_php(m::ARRAY_REMOVE_FIRST, "g([1, 2]);", &[("1, ", "")]);
        assert_php(m::ARRAY_REMOVE_FIRST, "g(in_array($a, [1, 2])); [$a, $b] = [1, 2];", &[]);
        assert_php(m::ARROW_TO_GREATER, "g(['a' => $a->b(), 'c' => 1]);", &[("'a' => $a->b()", "'a' > $a->b()")]);
        assert_php(m::SPREAD_TO_VALUE, "g([...$a]);", &[("[...$a]", "$a")]);
        assert_php(m::SPREAD_FIRST, "g([...$a, 1]);", &[("...$a", "[...$a][0]")]);
        assert_php(m::SPREAD_REMOVAL, "g([...$a, 1]);", &[("...$a", "$a")]);
        assert_php(m::YIELD_REMOVE_KEY, "yield $a => $b;", &[("yield $a => $b", "yield $b")]);
        assert_php(m::YIELD_GREATER, "yield $a => $b;", &[("yield $a => $b", "yield $a > $b")]);
        assert_php(m::RETURN_REMOVAL, "if ($a) { return 1; } return null;", &[("return 1;", "")]);
        assert_eq!(
            php_only(m::RETURN_FIRST, "<?php function f($a): array { return $a; }"),
            [("$a".to_string(), "\\count($a) > 1 ? \\array_slice($a, 0, 1, true) : $a".to_string())]
        );
    }

    #[test]
    fn php_calls_have_the_mutants_of_infection() {
        assert_php(m::ROUND_SWAP, "g(round($a, 2));", &[("round($a, 2)", "floor($a)"), ("round($a, 2)", "ceil($a)")]);
        assert_php(m::CALL_TO_TRUE, "g(array_any($a, $b));", &[("array_any($a, $b)", "true")]);
        assert_php(m::MB_TO_BYTES, "g(mb_strlen($a, 'UTF-8'));", &[("mb_strlen($a, 'UTF-8')", "\\strlen($a)")]);
        assert_php(m::MB_TO_BYTES, "g(mb_convert_case($a, MB_CASE_TITLE));", &[("mb_convert_case($a, MB_CASE_TITLE)", "\\ucwords($a)")]);
        assert_php(m::MB_TO_BYTES, "g(mb_strlen(...), mb_convert_case($a, $b));", &[]);
        assert_php(m::BC_TO_OPERATOR, "g(bcadd($a, $b, 2));", &[("bcadd($a, $b, 2)", "(string) ($a + $b)")]);
        assert_php(m::BC_TO_OPERATOR, "g(bccomp($a, $b));", &[("bccomp($a, $b)", "$a <=> $b")]);
        assert_php(m::REGEX_NO_QUOTE, "g(preg_quote($a));", &[("preg_quote($a)", "$a")]);
        let pattern = "g(preg_match('/^a$/iu', $a, $m));";
        let of = |with: &str| format!("preg_match('{with}', $a, $m)");
        let whole = of("/^a$/iu");
        assert_php(m::REGEX_NO_CARET, pattern, &[(&whole, &of("/a$/iu"))]);
        assert_php(m::REGEX_NO_DOLLAR, pattern, &[(&whole, &of("/^a/iu"))]);
        assert_php(m::REGEX_NO_FLAG, pattern, &[(&whole, &of("/^a$/u")), (&whole, &of("/^a$/i"))]);
        assert_php(m::REGEX_NO_MATCHES, pattern, &[(&whole, "(int) ($m = [])")]);
        assert_php(m::REGEX_NO_CARET, "g(preg_match($b, $a), preg_match(\"/^{$b}/\", $a), preg_match('^a^', $a));", &[]);
        assert_php(m::NULLSAFE_REMOVAL, "g($a?->b->c);", &[("$a?->b", "$a->b")]);
        // The operand that is left stands on its own.
        assert_php(
            m::UNWRAP,
            "g(array_merge($a, $b ?: []));",
            &[("array_merge($a, $b ?: [])", "$a"), ("array_merge($a, $b ?: [])", "($b ?: [])")],
        );
    }

    #[test]
    fn php_statements_have_the_mutants_of_infection() {
        assert_php(m::LOOP_TO_FALSE, "while ($a) { g(); }", &[("$a", "false")]);
        assert_php(m::LOOP_TO_FALSE, "while (false) { g(); }", &[]);
        assert_php(m::MATCH_ARM_REMOVAL, "g(match ($a) { 1, 2 => 3, default => 4 });", &[("1,", ""), (", 2", ""), ("default => 4", "")]);
        assert_php(m::SHARED_CASE_REMOVAL, "switch ($a) { case 1: case 2: g(); break; case 3: h(); }", &[("case 1:", ""), ("case 2:", "")]);
        assert_php(m::CATCH_TYPE_REMOVAL, "try { g(); } catch (A | B $e) { h(); }", &[("A |", ""), (" | B", "")]);
        let two = "try { g(); } catch (A $e) { h(); } catch (B $e) { }";
        assert_php(m::CATCH_REMOVAL, two, &[("catch (A $e) { h(); }", "")]);
        let last = "try { g(); } catch (A $e) { } finally { h(); }";
        assert_php(m::FINALLY_REMOVAL, last, &[("finally { h(); }", "")]);
        assert_php(m::FINALLY_UNWRAP, last, &[("finally { h(); }", "h();")]);
        assert_php(m::FINALLY_REMOVAL, "try { g(); } finally { h(); }", &[]);
        // A static variable can be declared only once in a function, so the statement cannot be written twice.
        assert_php(m::FINALLY_UNWRAP, "try { static $n; } finally { h(); }", &[]);
    }

    #[test]
    fn php_methods_are_hidden_when_nothing_needs_them_shown() {
        let public = |source: &str| php_only(m::PUBLIC_TO_PROTECTED, source).len();
        let protected = |source: &str| php_only(m::PROTECTED_TO_PRIVATE, source).len();
        assert_eq!(public("<?php class A { public function f() { g(); } }"), 1);
        assert_eq!(public("<?php class A { function f() { g(); } }"), 1);
        assert_eq!(protected("<?php class A { protected function f() { g(); } }"), 1);
        // A constructor, a magic class, a parent that is not known, a method of an interface, and a generator.
        assert_eq!(public("<?php class A { public function __construct() { g(); } }"), 0);
        assert_eq!(public("<?php class A { public function f() { g(); } public function __call($n, $a) { } }"), 0);
        assert_eq!(public("<?php class A extends Elsewhere { public function f() { g(); } }"), 0);
        assert_eq!(public("<?php class A implements \\Countable { public function count(): int { return 1; } }"), 0);
        assert_eq!(public("<?php class A { public function f() { yield 1; } }"), 0);
        assert_eq!(protected("<?php final class A { protected function f() { g(); } }"), 0);
    }

    #[test]
    fn php_places_each_kind_where_its_syntax_allows() {
        let placed = |source: &str| place(&analyzed(Language::Php, source), &|i| i as u32 + 1, &HashSet::new()).code;
        // A default value has to be a constant expression. The function's first statement tells which tests reach it.
        let default = placed("<?php function f($a = 5) { }");
        assert!(default.contains("\\MutateNetMutant1::ON ? ("), "{default}");
        assert!(default.contains("\\mutate_net_on(1);"), "{default}");
        let arrow = placed("<?php $f = fn ($a = 5) => $a;");
        assert!(arrow.contains("&& false ? null : ("), "{arrow}");
        let method = placed("<?php class A { public function f() { g(); } }");
        assert!(method.contains("{ \\mutate_net_hide(self::class, 'protected'); }"), "{method}");
        // An argument by reference stays a variable.
        let reference = placed("<?php function f($a) { return end($a); }");
        assert!(reference.contains("end($a)"), "{reference}");
    }

    #[test]
    fn a_comment_switches_a_line_off() {
        assert!(java("int x = a + b; // mutate.net ignore").is_empty());
    }

    #[test]
    fn java_streams_have_mutants_in_files_that_import_them() {
        let rx = |import: &str, body: &str| -> Vec<String> {
            let source = format!("import {import};\nclass A {{ {body} }}");
            mutants(Language::Java, &source).into_iter().filter(|m| m.starts_with("rx.")).collect()
        };
        let reactor = "reactor.core.publisher.Flux";
        assert_eq!(
            rx(reactor, "Flux<Integer> f(Flux<Integer> a) { return a.take(2); }"),
            ["rx.take-to-skip: a.take(2) -> a.skip(2)", "rx.remove-take: a.take(2) -> a"]
        );
        assert_eq!(rx("java.util.stream.Stream", "Stream<Integer> f(Stream<Integer> a) { return a.filter(x -> x > 1); }"), [""; 0]);
        assert_eq!(rx(reactor, "Flux<T> f() { return Flux.zip(a, b); }"), [""; 0]);
        assert_eq!(rx(reactor, "Flux<T> f() { return a.sample(PERIOD); }"), ["rx.remove-throttle: a.sample(PERIOD) -> a"]);
        assert_eq!(
            rx(
                "io.reactivex.rxjava3.core.Flowable",
                "void f() { a.subscribe(x -> g(x), e -> h(e)); a.subscribe(this::g, this::h, () -> i()); }"
            ),
            [
                "rx.drop-error-handler: a.subscribe(x -> g(x), e -> h(e)) -> a.subscribe(x -> g(x))",
                "rx.drop-completed-handler: a.subscribe(this::g, this::h, () -> i()) -> a.subscribe(this::g, this::h)"
            ]
        );
        assert_eq!(
            rx(reactor, "void f() { sink.error(e); log.error(e); a.onError(e); g(x -> sink.error(x)); }"),
            ["rx.error-to-completed: sink.error(e) -> sink.complete()", "rx.error-to-completed: a.onError(e) -> a.onComplete()"]
        );
    }

    #[test]
    fn php_streams_have_mutants_in_files_that_use_them() {
        let rx = |source: &str| -> Vec<String> { mutants(Language::Php, source).into_iter().filter(|m| m.starts_with("rx.")).collect() };
        assert_eq!(
            rx("<?php use Rx\\Observable; function f($a) { return $a->shareReplay(1)->concat($b); }"),
            [
                "rx.concat-to-merge: $a->shareReplay(1)->concat($b) -> $a->shareReplay(1)->merge($b)",
                "rx.replay-to-publish: $a->shareReplay(1) -> $a->share()",
                "rx.remove-share: $a->shareReplay(1) -> $a"
            ]
        );
        assert_eq!(
            rx("<?php use Rx\\Observable; function f($a) { $a->subscribe($n, $e, $c); $a->onError($x); }"),
            [
                "rx.drop-error-handler: $a->subscribe($n, $e, $c) -> $a->subscribe($n, null, $c)",
                "rx.drop-completed-handler: $a->subscribe($n, $e, $c) -> $a->subscribe($n, $e)",
                "rx.error-to-completed: $a->onError($x) -> $a->onCompleted()"
            ]
        );
        assert_eq!(rx("<?php function f($a) { return $a->filter($p); }"), [""; 0]);
    }

    #[test]
    fn keys_do_not_depend_on_what_is_around_the_function() {
        let key = |source: &str| analyzed(Language::C, source).mutations[0].key.clone();
        assert_eq!(key("int f(int a) { return a; }"), key("int before;\nint f(int a)\n{ return a; }"));
        assert_ne!(key("int f(int a) { return a; }"), key("int g(int a) { return a; }"));
    }
}
