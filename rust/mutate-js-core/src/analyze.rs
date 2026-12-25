//! Finds the mutants in one file: parses it with oxc, walks the AST with a stack of ancestors, and records each
//! mutation as text edits on the original source. The placement rules mirror the Babel engine
//! (js/src/instrument.mjs): no mutant where wrapping the code in a conditional would not compile or would change
//! only a type.

use oxc_allocator::Allocator;
use oxc_ast::AstKind;
use oxc_ast::ast::*;
use oxc_ast_visit::Visit;
use oxc_parser::{ParseOptions, Parser};
use oxc_span::{GetSpan, SourceType, Span};
use oxc_syntax::operator::{UnaryOperator, UpdateOperator};
use sha2::{Digest, Sha256};

use crate::mutators::{self, ASSIGNMENT, BINARY, LOGICAL};
use crate::regex;
use crate::rxjs;
use crate::store::StoreFile;

#[derive(Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Debug)]
pub enum SiteKind {
    /// A statement, removed by wrapping it in `if (!switch) { ... }`. Sorts first: it encloses an expression site
    /// with the same span.
    Statement,
    Expression,
}

/// A replacement of the source range `start..end` (byte offsets).
#[derive(Clone, Debug)]
pub struct Edit {
    pub start: u32,
    pub end: u32,
    pub text: String,
}

#[derive(Clone, Debug)]
pub struct Mutation {
    pub id: &'static str,
    pub kind: SiteKind,
    pub start: u32,
    pub end: u32,
    /// Edits that turn the node's text into the mutant; empty for a removed statement.
    pub edits: Vec<Edit>,
    /// The node starts a statement in a statement list, so a `(` in front of it needs a `;` before it.
    pub needs_semicolon: bool,
    pub suppressed: bool,
    /// See [`Collector::runs_once`].
    pub runs_once: bool,
    pub key: String,
    pub original_text: String,
    pub replacement_text: String,
}

pub struct Analysis {
    pub source: String,
    pub mutations: Vec<Mutation>,
    /// Where the runtime prelude goes: after a hashbang line and the directive prologue.
    pub prelude_at: u32,
    /// The names mutants give RxJS modules, each with the statement that a file with such a mutant needs.
    pub rxjs: Vec<(&'static str, String)>,
}

/// Picks the parser mode from the file name: TypeScript for .ts/.mts/.cts/.tsx, JSX for .jsx/.tsx/.js.
pub fn source_type(path: &str) -> SourceType {
    let lower = path.to_ascii_lowercase();
    let typescript = lower.ends_with(".ts") || lower.ends_with(".mts") || lower.ends_with(".cts") || lower.ends_with(".tsx");
    let jsx = lower.ends_with(".tsx") || lower.ends_with(".jsx") || lower.ends_with(".js");
    let base = if lower.ends_with(".cjs") || lower.ends_with(".cts") {
        SourceType::cjs()
    } else if lower.ends_with(".mjs") || lower.ends_with(".mts") {
        SourceType::mjs()
    } else {
        SourceType::unambiguous()
    };

    base.with_typescript(typescript).with_jsx(jsx)
}

pub fn analyze(source: &str, file_path: &str, enabled: &dyn Fn(&str) -> bool) -> Result<Analysis, String> {
    let allocator = Allocator::default();
    let parsed = Parser::new(&allocator, source, source_type(file_path))
        .with_options(ParseOptions { preserve_parens: false, ..ParseOptions::default() })
        .parse();
    if let Some(error) = parsed.diagnostics.errors().next() {
        return Err(error.to_string());
    }

    let program = &parsed.program;
    let suppressions = suppressions(source, program);
    let mut visitor =
        Collector { source, stack: Vec::new(), found: Vec::new(), enabled, comments: comment_spans(program), rxjs: rxjs::Names::of(program), store: StoreFile::of(program) };
    visitor.visit_program(program);

    let mut prelude_at = program.hashbang.as_ref().map_or(0, |h| {
        // The line after the hashbang.
        source[h.span.end as usize..].find('\n').map_or(source.len() as u32, |i| h.span.end + i as u32 + 1)
    });
    if let Some(last) = program.directives.last() {
        prelude_at = prelude_at.max(last.span.end);
    }

    let lines = LineIndex::new(source);
    let mut mutations = Vec::new();
    let mut members = std::collections::HashMap::new();
    for found in visitor.found {
        let line = lines.line_of(found.start);
        let suppressed = suppressions
            .iter()
            .find(|(l, _)| *l == line)
            .is_some_and(|(_, patterns)| patterns.iter().any(|p| mutators::matches(p, found.id)));
        let original_text = source[found.start as usize..found.end as usize].to_string();
        let replacement_text = match found.kind {
            _ if found.shown.is_some() => found.shown.unwrap_or_default().to_string(),
            SiteKind::Statement => ";".to_string(),
            SiteKind::Expression => collapse(&apply(source, found.start, found.end, &found.edits)),
        };
        let member = members
            .entry((found.member.start, found.member.end))
            .or_insert_with(|| MemberText::new(source, found.member, &visitor.comments));
        let key = key_for(file_path, &found, member);
        mutations.push(Mutation {
            id: found.id,
            kind: found.kind,
            start: found.start,
            end: found.end,
            edits: found.edits,
            needs_semicolon: found.needs_semicolon,
            suppressed,
            runs_once: found.runs_once,
            key,
            original_text,
            replacement_text,
        });
    }

    Ok(Analysis { source: source.to_string(), mutations, prelude_at, rxjs: visitor.rxjs.preludes() })
}

struct Found {
    id: &'static str,
    kind: SiteKind,
    start: u32,
    end: u32,
    edits: Vec<Edit>,
    needs_semicolon: bool,
    member_path: String,
    member: Span,
    /// The replacement as the reports show it, for one whose code means nothing to a reader.
    shown: Option<&'static str>,
    runs_once: bool,
}

pub(crate) struct Collector<'a, 's> {
    pub(crate) source: &'s str,
    /// The nodes around the one being looked at, outermost first.
    pub(crate) stack: Vec<AstKind<'a>>,
    found: Vec<Found>,
    enabled: &'s dyn Fn(&str) -> bool,
    comments: Vec<Span>,
    rxjs: rxjs::Names,
    pub(crate) store: StoreFile,
}

impl<'a> Visit<'a> for Collector<'a, '_> {
    fn enter_node(&mut self, kind: AstKind<'a>) {
        self.collect(kind);
        self.stack.push(kind);
    }

    fn leave_node(&mut self, _kind: AstKind<'a>) {
        self.stack.pop();
    }

    // Decorators run when the class is defined and must stay constant expressions in TypeScript: not mutated.
    fn visit_decorator(&mut self, _it: &Decorator<'a>) {}
}

impl<'a> Collector<'a, '_> {
    pub(crate) fn parent(&self) -> Option<&AstKind<'a>> {
        self.stack.last()
    }

    fn push(&mut self, id: &'static str, kind: SiteKind, span: Span, edits: Vec<Edit>) {
        if !(self.enabled)(id) {
            return;
        }

        let (member_path, member) = self.enclosing_member();
        let needs_semicolon = kind == SiteKind::Expression && self.starts_statement_in_list(span);
        let runs_once = self.runs_once();
        self.found.push(Found { id, kind, start: span.start, end: span.end, edits, needs_semicolon, member_path, member, shown: None, runs_once });
    }

    /// Records a mutant that replaces the whole expression at `span`.
    pub(crate) fn replace(&mut self, id: &'static str, span: Span, text: String) {
        self.push(id, SiteKind::Expression, span, vec![Edit { start: span.start, end: span.end, text }]);
    }

    /// The same, with the text the reports show instead of the code.
    pub(crate) fn replace_shown(&mut self, id: &'static str, span: Span, text: String, shown: &'static str) {
        let before = self.found.len();
        self.replace(id, span, text);
        if let Some(found) = self.found.get_mut(before) {
            found.shown = Some(shown);
        }
    }

    fn collect(&mut self, kind: AstKind<'a>) {
        if self.statement_mutations(kind) {
            return;
        }

        // A chain has no mutants of its own: the call or member it holds stands for it, as Babel has no chain node.
        if matches!(kind, AstKind::TSAsExpression(_) | AstKind::ChainExpression(_)) || !is_expression(&kind) || self.cannot_place(&kind) {
            return;
        }

        let span = kind.span();
        let whole = |text: &str| vec![Edit { start: span.start, end: span.end, text: text.to_string() }];
        match kind {
            AstKind::BinaryExpression(e) => {
                let op = e.operator.as_str();
                for (id, to) in mutators::lookup(BINARY, op) {
                    if let Some(edit) = self.operator_edit(e.left.span().end, e.right.span().start, op, to) {
                        self.push(id, SiteKind::Expression, span, vec![edit]);
                    }
                }
            }
            AstKind::LogicalExpression(e) => {
                let op = e.operator.as_str();
                for (id, to) in mutators::lookup(LOGICAL, op) {
                    if let Some(edit) = self.operator_edit(e.left.span().end, e.right.span().start, op, to) {
                        self.push(id, SiteKind::Expression, span, vec![edit]);
                    }
                }
            }
            AstKind::AssignmentExpression(e) => {
                let op = e.operator.as_str();
                for (id, to) in mutators::lookup(ASSIGNMENT, op) {
                    if let Some(edit) = self.operator_edit(e.left.span().end, e.right.span().start, op, to) {
                        self.push(id, SiteKind::Expression, span, vec![edit]);
                    }
                }
            }
            AstKind::UnaryExpression(e) => {
                let id = match e.operator {
                    UnaryOperator::LogicalNot => Some("unary.not-removal"),
                    UnaryOperator::UnaryNegation if !matches!(e.argument, Expression::NumericLiteral(_) | Expression::BigIntLiteral(_)) => {
                        Some("unary.negate-removal")
                    }
                    UnaryOperator::BitwiseNot => Some("unary.bitwise-not-removal"),
                    _ => None,
                };
                if let Some(id) = id {
                    // Drop the operator only: the argument keeps any parentheses around it.
                    self.push(id, SiteKind::Expression, span, vec![Edit { start: span.start, end: span.start + 1, text: String::new() }]);
                }
                if e.operator == UnaryOperator::UnaryPlus {
                    self.push(
                        "unary.plus-to-minus",
                        SiteKind::Expression,
                        span,
                        vec![Edit { start: span.start, end: span.start + 1, text: "-".to_string() }],
                    );
                }
            }
            AstKind::UpdateExpression(e) => {
                let (id, to) = match e.operator {
                    UpdateOperator::Increment => ("update.inc-to-dec", "--"),
                    UpdateOperator::Decrement => ("update.dec-to-inc", "++"),
                };
                let at = if e.prefix { span.start } else { span.end - 2 };
                if &self.source[at as usize..at as usize + 2] == e.operator.as_str() {
                    self.push(id, SiteKind::Expression, span, vec![Edit { start: at, end: at + 2, text: to.to_string() }]);
                }
            }
            AstKind::BooleanLiteral(b) => {
                let (id, to) = if b.value { ("bool.true-to-false", "false") } else { ("bool.false-to-true", "true") };
                self.push(id, SiteKind::Expression, span, whole(to));
            }
            AstKind::StringLiteral(s) => {
                if s.value.is_empty() {
                    self.push("string.empty-to-text", SiteKind::Expression, span, whole("\"mutate.net\""));
                } else {
                    self.push("string.to-empty", SiteKind::Expression, span, whole("\"\""));
                }
                self.regex_string_mutations(s, span);
            }
            AstKind::RegExpLiteral(r) => {
                // The pattern and flags as written: between the first and the last slash, and after it.
                let raw = &self.source[span.start as usize..span.end as usize];
                if let Some(last) = raw.rfind('/')
                    && last > 0
                {
                    let (pattern, flags) = (&raw[1..last], &raw[last + 1..]);
                    debug_assert_eq!(pattern, r.regex.pattern.text.as_str());
                    for m in regex::mutate_pattern(pattern, flags, true) {
                        self.push(m.id, SiteKind::Expression, span, whole(&format!("/{}/{flags}", m.pattern)));
                    }
                }
            }
            AstKind::TemplateLiteral(t) => {
                if !t.expressions.is_empty() || t.quasis.iter().any(|q| !q.value.raw.is_empty()) {
                    self.push("string.template-to-empty", SiteKind::Expression, span, whole("``"));
                }
            }
            AstKind::ArrayExpression(a) => {
                if a.elements.is_empty() {
                    self.push("array.empty-to-filled", SiteKind::Expression, span, whole("[\"mutate.net\"]"));
                } else {
                    self.push("array.to-empty", SiteKind::Expression, span, whole("[]"));
                }
            }
            AstKind::ObjectExpression(o) => {
                if !o.properties.is_empty() {
                    self.push("object.to-empty", SiteKind::Expression, span, whole("{}"));
                    self.observer_mutations(o, span);
                }
            }
            AstKind::StaticMemberExpression(_) | AstKind::ComputedMemberExpression(_) | AstKind::PrivateFieldExpression(_) => {
                self.optional_mutations(&kind, span);
            }
            AstKind::CallExpression(call) => {
                self.optional_mutations(&kind, span);
                self.call_mutations(call, span);
            }
            _ => {}
        }

        // A condition that decides control flow can be forced either way, and so can a comparison or a logical
        // expression anywhere else.
        let is_boolean = match kind {
            AstKind::BinaryExpression(e) => BOOLEAN_OPERATORS.contains(&e.operator.as_str()),
            AstKind::LogicalExpression(e) => e.operator.as_str() != "??",
            _ => false,
        };
        if (self.is_test(span) || is_boolean) && !matches!(kind, AstKind::BooleanLiteral(_)) {
            self.push("cond.to-true", SiteKind::Expression, span, whole("true"));
            self.push("cond.to-false", SiteKind::Expression, span, whole("false"));
        }

        // An arrow function's expression body can give nothing back.
        // The call or member that is a whole optional chain stands for the chain.
        let (body_parent, body_span) = match self.parent() {
            Some(AstKind::ChainExpression(chain)) => (self.stack.len().checked_sub(2).map(|i| &self.stack[i]), chain.span),
            parent => (parent, span),
        };
        let is_arrow_body = matches!(body_parent, Some(AstKind::ArrowFunctionExpression(a))
            if !matches!(a.body, ArrowFunctionBody::FunctionBody(_)) && a.body.span() == body_span);
        let is_undefined = matches!(kind, AstKind::IdentifierReference(id) if id.name == "undefined");
        if is_arrow_body && !is_undefined {
            self.push("arrow.to-undefined", SiteKind::Expression, span, whole("undefined"));
        }

        self.store_mutations(kind, span);
    }

    /// Mutations for a statement: removing a call made for its side effects, an assignment or increment, a jump, or
    /// the whole body of a function, if, else, loop or try. True when `kind` is an expression statement, which has no
    /// expression mutants of its own.
    fn statement_mutations(&mut self, kind: AstKind<'a>) -> bool {
        let span = kind.span();
        let id = match kind {
            AstKind::ExpressionStatement(statement) => {
                let call = match &statement.expression {
                    Expression::CallExpression(call) => Some(call),
                    Expression::AwaitExpression(a) => match &a.argument {
                        Expression::CallExpression(call) => Some(call),
                        _ => None,
                    },
                    _ => None,
                };
                let id = match call {
                    // super() must run in a derived constructor.
                    Some(c) if c.callee.is_super() => None,
                    Some(_) => Some("statement.call-removal"),
                    None if matches!(statement.expression, Expression::AssignmentExpression(_) | Expression::UpdateExpression(_)) => {
                        Some("statement.expression-removal")
                    }
                    None => None,
                };
                if let Some(id) = id
                    && !self.is_sole_statement_of_removed_block(span)
                {
                    self.push(id, SiteKind::Statement, span, Vec::new());
                }

                return true;
            }
            AstKind::ThrowStatement(_) | AstKind::BreakStatement(_) | AstKind::ContinueStatement(_) => "statement.jump-removal",
            AstKind::ReturnStatement(r) if r.argument.is_none() => "statement.jump-removal",
            AstKind::BlockStatement(b) if !b.body.is_empty() && is_body_block(span, self.parent()) => {
                self.push("block.removal", SiteKind::Statement, span, Vec::new());
                return false;
            }
            AstKind::FunctionBody(b) if !b.statements.is_empty() && b.directives.is_empty() && is_function_body(self.parent()) && !self.sets_fields_after_super(b, 1) => {
                self.push("block.removal", SiteKind::Statement, span, Vec::new());
                return false;
            }
            _ => return false,
        };
        if !self.is_sole_statement_of_removed_block(span) {
            self.push(id, SiteKind::Statement, span, Vec::new());
        }

        false
    }

    /// True for the only statement of a body block that block.removal removes, so the two would be the same mutant.
    /// The block mutant is kept, as StrykerJS reports it as a BlockStatement.
    fn is_sole_statement_of_removed_block(&self, span: Span) -> bool {
        let grandparent = self.stack.len().checked_sub(2).map(|i| &self.stack[i]);
        match self.parent() {
            Some(AstKind::BlockStatement(b)) => b.body.len() == 1 && b.body[0].span() == span && is_body_block(b.span, grandparent),
            Some(AstKind::FunctionBody(b)) => {
                b.statements.len() == 1 && b.directives.is_empty() && b.statements[0].span() == span && is_function_body(grandparent) && !self.sets_fields_after_super(b, 2)
            }
            _ => false,
        }
    }

    /// True for a constructor that calls super() in a class with field initializers or parameter properties. Compilers put
    /// those right after a super() at the top level of the body, and before the whole body when an `if` hides it, which
    /// would break the unmutated code. StrykerJS leaves these bodies out too. `depth` is how far up the stack the
    /// constructor's function is.
    fn sets_fields_after_super(&self, body: &FunctionBody, depth: usize) -> bool {
        let ancestor = |up: usize| self.stack.len().checked_sub(depth + up).map(|i| &self.stack[i]);
        let (Some(AstKind::Function(function)), Some(AstKind::MethodDefinition(method)), Some(AstKind::ClassBody(class))) =
            (ancestor(0), ancestor(1), ancestor(2))
        else {
            return false;
        };
        method.kind.is_constructor()
            && body.statements.iter().any(|s| {
                matches!(s, Statement::ExpressionStatement(e) if matches!(&e.expression, Expression::CallExpression(c) if c.callee.is_super()))
            })
            && (function.params.items.iter().any(|p| p.accessibility.is_some() || p.readonly || p.r#override)
                || class.body.iter().any(|m| matches!(m, ClassElement::PropertyDefinition(p) if !p.r#static && p.value.is_some())))
    }

    /// One optional.removal per `?.` in the chain whose top is this member or call, innermost first.
    fn optional_mutations(&mut self, kind: &AstKind<'a>, span: Span) {
        if !matches!(self.parent(), Some(AstKind::ChainExpression(_))) {
            return;
        }

        let mut links = Vec::new();
        let (mut expression, mut link) = match kind {
            AstKind::StaticMemberExpression(m) => (&m.object, Some((m.optional, m.object.span().end, m.property.span.start, "."))),
            AstKind::ComputedMemberExpression(m) => (&m.object, Some((m.optional, m.object.span().end, m.expression.span().start, ""))),
            AstKind::PrivateFieldExpression(m) => (&m.object, Some((m.optional, m.object.span().end, m.field.span.start, "."))),
            AstKind::CallExpression(c) => (&c.callee, Some((c.optional, c.callee.span().end, c.span.end, ""))),
            _ => return,
        };
        while let Some((optional, from, to, text)) = link {
            if optional && let Some(at) = self.find_outside_comments(from, to, "?.") {
                links.push(Edit { start: at, end: at + 2, text: text.to_string() });
            }

            // A parenthesized chain inside the chain, `(a?.b)?.c`: its links belong to this chain too.
            if let Expression::ChainExpression(chain) = expression {
                if let ChainElement::CallExpression(c) = &chain.expression {
                    expression = &c.callee;
                    link = Some((c.optional, c.callee.span().end, c.span.end, ""));
                    continue;
                }

                if let Some(inner) = chain.expression.as_member_expression() {
                    expression = inner.object();
                    link = Some((inner.optional(), inner.object().span().end, inner.span().end, "."));
                    if let MemberExpression::ComputedMemberExpression(m) = inner {
                        link = Some((m.optional, m.object.span().end, m.expression.span().start, ""));
                    }
                    continue;
                }
            }

            link = match expression {
                Expression::StaticMemberExpression(m) => Some((m.optional, m.object.span().end, m.property.span.start, ".")),
                Expression::ComputedMemberExpression(m) => Some((m.optional, m.object.span().end, m.expression.span().start, "")),
                Expression::PrivateFieldExpression(m) => Some((m.optional, m.object.span().end, m.field.span.start, ".")),
                Expression::CallExpression(c) => Some((c.optional, c.callee.span().end, c.span.end, "")),
                _ => None,
            };
            expression = match expression {
                Expression::StaticMemberExpression(m) => &m.object,
                Expression::ComputedMemberExpression(m) => &m.object,
                Expression::PrivateFieldExpression(m) => &m.object,
                Expression::CallExpression(c) => &c.callee,
                _ => expression,
            };
        }

        for edit in links.into_iter().rev() {
            self.push("optional.removal", SiteKind::Expression, span, vec![edit]);
        }
    }

    /// Mutations of a string literal that is the pattern of `new RegExp("...")` or `RegExp("...")`, with no flags or a
    /// string literal for them. The replacement keeps the literal's quotes.
    fn regex_string_mutations(&mut self, literal: &StringLiteral<'a>, span: Span) {
        let (callee, arguments) = match self.parent() {
            Some(AstKind::NewExpression(n)) => (&n.callee, &n.arguments),
            Some(AstKind::CallExpression(c)) if !c.optional => (&c.callee, &c.arguments),
            _ => return,
        };
        let is_regexp = matches!(callee, Expression::Identifier(id) if id.name == "RegExp");
        let is_pattern = matches!(arguments.first(), Some(Argument::StringLiteral(s)) if s.span == span);
        let Some(pattern) = literal.value.as_str() else { return };
        if !is_regexp || !is_pattern {
            return;
        }

        let flags = match arguments.get(1) {
            None => "",
            Some(Argument::StringLiteral(f)) => match f.value.as_str() {
                Some(flags) => flags,
                None => return,
            },
            Some(_) => return,
        };
        let quote = if self.source[span.start as usize..].starts_with('\'') { '\'' } else { '"' };
        for m in regex::mutate_pattern(pattern, flags, false) {
            let text = regex::quote_string(&m.pattern, quote);
            self.push(m.id, SiteKind::Expression, span, vec![Edit { start: span.start, end: span.end, text }]);
        }
    }

    /// Mutations of the observer in `stream.subscribe({ next, error, complete })`: one handler less.
    fn observer_mutations(&mut self, observer: &ObjectExpression<'a>, span: Span) {
        let is_observer = matches!(self.parent(), Some(parent @ AstKind::CallExpression(call))
            if call.arguments.first().is_some_and(|a| a.span() == span)
                && matches!(&call.callee, Expression::StaticMemberExpression(m) if m.property.name == "subscribe")
                && !contains_optional_link(parent));
        if !is_observer || observer.properties.len() < 2 {
            return;
        }

        for (i, property) in observer.properties.iter().enumerate() {
            let key = match property {
                ObjectPropertyKind::ObjectProperty(p) => &p.key,
                ObjectPropertyKind::MethodProperty(p) => &p.key,
                ObjectPropertyKind::SpreadProperty(_) => continue,
            };
            let id = match key {
                PropertyKey::StaticIdentifier(key) if key.name == "error" => "rx.drop-error-handler",
                PropertyKey::StaticIdentifier(key) if key.name == "complete" => "rx.drop-completed-handler",
                _ => continue,
            };

            // With the comma behind it, or for the last one the comma in front.
            let edit = match observer.properties.get(i + 1) {
                Some(next) => Edit { start: property.span().start, end: next.span().start, text: String::new() },
                None => Edit { start: observer.properties[i - 1].span().end, end: property.span().end, text: String::new() },
            };
            self.push(id, SiteKind::Expression, span, vec![edit]);
        }
    }

    /// Mutations of a call in a file that uses RxJS: an operator, `subscribe` with handlers in a row, or
    /// `subject.error(e)`. True for an operator, which is not an array method of the same name.
    fn rxjs_mutations(&mut self, call: &CallExpression<'a>, span: Span) -> bool {
        if !self.rxjs.any() || contains_optional_link(&AstKind::CallExpression(call)) {
            return matches!(&call.callee, Expression::StaticMemberExpression(m) if self.rxjs.is_namespace(&m.object));
        }

        let callee = call.callee.span();
        let operator = match &call.callee {
            Expression::Identifier(id) => self.rxjs.operators.get(id.name.as_str()).map(|(name, alias)| (name.clone(), callee, alias.map(|a| format!("{a}.")))),
            Expression::StaticMemberExpression(m) if self.rxjs.is_namespace(&m.object) => {
                Some((m.property.name.to_string(), m.property.span, Some(String::new())))
            }
            _ => None,
        };
        if let Some((name, at, prefix)) = operator {
            for (id, to) in rxjs::swaps(&name, &call.arguments) {
                let Some(prefix) = &prefix else { break };
                let mut edits = vec![Edit { start: at.start, end: at.end, text: format!("{prefix}{to}") }];
                if name == "shareReplay" {
                    edits.push(Edit { start: callee.end, end: span.end, text: "()".to_string() });
                }
                self.push(id, SiteKind::Expression, span, edits);
            }

            if let Some(id) = rxjs::removal(&name) {
                self.push(id, SiteKind::Expression, span, vec![Edit { start: span.start, end: span.end, text: "source => source".to_string() }]);
            }

            return true;
        }

        let Expression::StaticMemberExpression(member) = &call.callee else { return false };
        let arguments = &call.arguments;
        if member.property.name == "subscribe" && (2..=3).contains(&arguments.len()) && !arguments.iter().any(|a| matches!(a, Argument::SpreadElement(_))) {
            let last = arguments.len() - 1;
            let without_last = Edit { start: arguments[last - 1].span().end, end: arguments[last].span().end, text: String::new() };
            let without_error = if last == 1 {
                without_last.clone()
            } else {
                Edit { start: arguments[1].span().start, end: arguments[1].span().end, text: "undefined".to_string() }
            };
            self.push("rx.drop-error-handler", SiteKind::Expression, span, vec![without_error]);
            if last == 2 {
                self.push("rx.drop-completed-handler", SiteKind::Expression, span, vec![without_last]);
            }
        }

        if member.property.name == "error" && arguments.len() == 1 && rxjs::is_observer_name(&member.object) {
            let name = member.property.span;
            let edits = vec![
                Edit { start: name.start, end: name.end, text: "complete".to_string() },
                Edit { start: name.end, end: span.end, text: "()".to_string() },
            ];
            self.push("rx.error-to-completed", SiteKind::Expression, span, edits);
        }

        false
    }

    fn call_mutations(&mut self, call: &CallExpression<'a>, span: Span) {
        if self.rxjs_mutations(call, span) {
            return;
        }

        let Expression::StaticMemberExpression(member) = &call.callee else { return };
        let name = member.property.name.as_str();
        if let Some(to) = mutators::method_swap(name) {
            let is_math = matches!(&member.object, Expression::Identifier(id) if id.name == "Math");
            if (name != "min" && name != "max") || is_math {
                let p = member.property.span;
                self.push("method.swap", SiteKind::Expression, span, vec![Edit { start: p.start, end: p.end, text: to.to_string() }]);
            }
        }

        let in_chain = call.optional || member.optional || matches!(self.parent(), Some(AstKind::ChainExpression(_)));
        if REMOVABLE_METHODS.contains(&name)
            && !in_chain
            && !member.object.is_super()
            && let Some(dot) = self.dot_before(member.object.span().end, member.property.span.start)
        {
            let id = if name == "filter" { "method.filter-removal" } else { "method.removal" };
            self.push(id, SiteKind::Expression, span, vec![Edit { start: dot, end: span.end, text: String::new() }]);
        }
    }

    /// The edit that replaces the operator `op` between two operands, skipping comments.
    fn operator_edit(&self, from: u32, to: u32, op: &str, replacement: &str) -> Option<Edit> {
        let at = self.find_outside_comments(from, to, op)?;
        Some(Edit { start: at, end: at + op.len() as u32, text: replacement.to_string() })
    }

    fn dot_before(&self, from: u32, to: u32) -> Option<u32> {
        self.find_outside_comments(from, to, ".")
    }

    fn find_outside_comments(&self, from: u32, to: u32, needle: &str) -> Option<u32> {
        let mut at = from;
        while at < to {
            if let Some(comment) = comment_at(&self.comments, at) {
                at = comment.end;
                continue;
            }

            if self.source[at as usize..to as usize].starts_with(needle) {
                return Some(at);
            }

            at += self.source[at as usize..].chars().next().map_or(1, |c| c.len_utf8() as u32);
        }

        None
    }

    /// True when the node is the test of an if, while, do-while or for statement, or of a conditional expression.
    fn is_test(&self, span: Span) -> bool {
        // The call or member that is a whole optional chain stands for the chain.
        let parent = match self.parent() {
            Some(AstKind::ChainExpression(_)) => self.stack.len().checked_sub(2).map(|i| &self.stack[i]),
            parent => parent,
        };
        match parent {
            Some(AstKind::IfStatement(s)) => s.test.span() == span,
            Some(AstKind::WhileStatement(s)) => s.test.span() == span,
            Some(AstKind::DoWhileStatement(s)) => s.test.span() == span,
            Some(AstKind::ForStatement(s)) => s.test.as_ref().is_some_and(|t| t.span() == span),
            Some(AstKind::ConditionalExpression(e)) => e.test.span() == span,
            _ => false,
        }
    }

    /// True where wrapping the node in a conditional would not compile or would change something other than a value.
    fn cannot_place(&self, kind: &AstKind<'a>) -> bool {
        let Some(&direct_parent) = self.parent() else { return true };
        // A call or member that is a whole optional chain (`a?.b()`) stands for the chain, so its context is the
        // chain's parent, as in Babel, where the chain has no node of its own.
        let (span, parent, below) = match direct_parent {
            AstKind::ChainExpression(chain) => match self.stack.len().checked_sub(2).map(|i| self.stack[i]) {
                Some(grandparent) => (chain.span, grandparent, false),
                None => return true,
            },
            _ => (kind.span(), direct_parent, contains_optional_link(kind)),
        };
        let parent = &parent;
        let blocked = match parent {
            AstKind::CallExpression(c) => c.callee.span() == span,
            AstKind::NewExpression(n) => n.callee.span() == span,
            AstKind::TaggedTemplateExpression(_) | AstKind::UpdateExpression(_) => true,
            AstKind::UnaryExpression(u) => u.operator == UnaryOperator::Delete,
            AstKind::ObjectProperty(p) => !p.key.is_computed() && p.key.span() == span,
            AstKind::ObjectMethodProperty(p) => !p.key.is_computed() && p.key.span() == span,
            AstKind::AssignmentTargetPropertyProperty(p) => !p.name.is_computed() && p.name.span() == span,
            AstKind::PropertyDefinition(p) => !p.key.is_computed() && p.key.span() == span,
            AstKind::MethodDefinition(m) => !m.key.is_computed() && m.key.span() == span,
            AstKind::AccessorProperty(p) => !p.key.is_computed() && p.key.span() == span,
            AstKind::BindingProperty(p) => !p.key.is_computed() && p.key.span() == span,
            AstKind::JSXAttribute(_) | AstKind::JSXElement(_) | AstKind::JSXFragment(_) => true,
            AstKind::ImportDeclaration(_)
            | AstKind::ExportNamedDeclaration(_)
            | AstKind::ExportFromDeclaration(_)
            | AstKind::ExportAllDeclaration(_)
            | AstKind::ImportExpression(_)
            | AstKind::ImportAttribute(_)
            | AstKind::ImportSpecifier(_)
            | AstKind::ExportSpecifier(_)
            | AstKind::Directive(_) => true,
            _ => false,
        };
        if blocked {
            return true;
        }

        // require('x') must keep a literal path.
        if let (AstKind::StringLiteral(_), AstKind::CallExpression(c)) = (kind, parent)
            && matches!(&c.callee, Expression::Identifier(id) if id.name == "require")
        {
            return true;
        }

        // Inside an optional chain a link must stay a member or call, or the short-circuit breaks. A member is a link
        // when it or anything below it in its object chain is optional (`a?.b.c`: both `.b` and `.c`).
        let link = match parent {
            AstKind::StaticMemberExpression(m) => Some((m.object.span(), m.optional)),
            AstKind::ComputedMemberExpression(m) => Some((m.object.span(), m.optional)),
            AstKind::PrivateFieldExpression(m) => Some((m.object.span(), m.optional)),
            _ => None,
        };
        if let Some((object, optional)) = link
            && object == span
            && (optional || below)
        {
            return true;
        }

        // Type positions, and declarations that only TypeScript has (enums, namespaces), up to the enclosing function.
        for ancestor in self.stack.iter().rev() {
            if matches!(ancestor, AstKind::Function(_) | AstKind::ArrowFunctionExpression(_) | AstKind::Program(_)) {
                break;
            }

            // A constructor parameter property (`private name = 'x'`): Babel holds it in a TS node, so it is not
            // mutated there either.
            if matches!(ancestor, AstKind::FormalParameter(p) if p.has_modifier()) {
                return true;
            }

            let name = format!("{:?}", ancestor.ty());
            if name.starts_with("TS")
                && !matches!(
                    name.as_str(),
                    "TSAsExpression" | "TSSatisfiesExpression" | "TSTypeAssertion" | "TSNonNullExpression" | "TSInstantiationExpression"
                )
            {
                return true;
            }
        }

        // Enum members must stay constant.
        self.stack.iter().any(|a| matches!(a, AstKind::TSEnumMember(_)))
    }

    /// True when an expression at `span` starts an expression statement that sits in a statement list.
    fn starts_statement_in_list(&self, span: Span) -> bool {
        for (i, ancestor) in self.stack.iter().enumerate().rev() {
            if ancestor.span().start != span.start {
                return false;
            }

            if let AstKind::ExpressionStatement(_) = ancestor {
                return matches!(
                    self.stack.get(i.wrapping_sub(1)),
                    Some(
                        AstKind::Program(_)
                            | AstKind::BlockStatement(_)
                            | AstKind::FunctionBody(_)
                            | AstKind::SwitchCase(_)
                            | AstKind::StaticBlock(_)
                            | AstKind::TSModuleBlock(_)
                    )
                );
            }
        }

        false
    }

    /// The dotted path of names around the node (Class.method, outer.inner) and the span of the nearest member.
    fn enclosing_member(&self) -> (String, Span) {
        let mut names = Vec::new();
        let mut member = None;
        for ancestor in &self.stack {
            let name = match ancestor {
                AstKind::Class(c) => c.id.as_ref().map(|id| id.name.to_string()),
                AstKind::Function(f) => f.id.as_ref().map(|id| id.name.to_string()),
                AstKind::VariableDeclarator(d) => d.id.get_identifier_name().map(|n| n.to_string()),
                AstKind::ObjectProperty(p) => key_name(&p.key),
                AstKind::ObjectMethodProperty(p) => key_name(&p.key),
                AstKind::PropertyDefinition(p) => key_name(&p.key),
                AstKind::MethodDefinition(m) => key_name(&m.key),
                _ => None,
            };
            if let Some(name) = name {
                names.push(name);
            }

            if matches!(
                ancestor,
                AstKind::Function(_)
                    | AstKind::ArrowFunctionExpression(_)
                    | AstKind::PropertyDefinition(_)
                    | AstKind::MethodDefinition(_)
                    | AstKind::VariableDeclarator(_)
            ) {
                member = Some(ancestor.span());
            }
        }

        (names.join("."), member.unwrap_or_else(|| self.stack.first().map_or(Span::default(), |p| p.span())))
    }
}

/// Methods whose call can be dropped, leaving the receiver: `xs.sort()` to `xs`.
const REMOVABLE_METHODS: &[&str] = &["filter", "reverse", "sort", "slice", "trim", "substring", "substr"];

const BOOLEAN_OPERATORS: &[&str] = &["==", "!=", "===", "!==", "<", "<=", ">", ">="];

/// True when the block at `span` is the body of an if, else, loop, try, catch or finally (`parent` is its parent).
fn is_body_block(span: Span, parent: Option<&AstKind>) -> bool {
    match parent {
        Some(AstKind::IfStatement(s)) => s.consequent.span() == span || s.alternate.as_ref().is_some_and(|a| a.span() == span),
        Some(AstKind::WhileStatement(s)) => s.body.span() == span,
        Some(AstKind::DoWhileStatement(s)) => s.body.span() == span,
        Some(AstKind::ForStatement(s)) => s.body.span() == span,
        Some(AstKind::ForInStatement(s)) => s.body.span() == span,
        Some(AstKind::ForOfStatement(s)) => s.body.span() == span,
        Some(AstKind::TryStatement(s)) => s.block.span == span || s.finalizer.as_ref().is_some_and(|f| f.span == span),
        Some(AstKind::CatchClause(c)) => c.body.span == span,
        _ => false,
    }
}

/// True when a function body's parent is a function, or an arrow function with a block body.
fn is_function_body(parent: Option<&AstKind>) -> bool {
    match parent {
        Some(AstKind::Function(_)) => true,
        Some(AstKind::ArrowFunctionExpression(a)) => matches!(a.body, ArrowFunctionBody::FunctionBody(_)),
        _ => false,
    }
}

/// The name a member path shows for a property key: `a`, `'a'` and `#a`; none for a computed or numeric key.
fn key_name(key: &PropertyKey) -> Option<String> {
    match key {
        PropertyKey::StaticIdentifier(id) => Some(id.name.to_string()),
        PropertyKey::StringLiteral(s) => s.value.as_str().map(str::to_string),
        PropertyKey::PrivateIdentifier(id) => Some(format!("#{}", id.name)),
        _ => None,
    }
}

/// True when a member or call has an optional link (`?.`) in it or below it in its object or callee chain, up to a
/// parenthesized chain.
fn contains_optional_link(kind: &AstKind) -> bool {
    let mut expression = match kind {
        AstKind::StaticMemberExpression(m) if !m.optional => &m.object,
        AstKind::ComputedMemberExpression(m) if !m.optional => &m.object,
        AstKind::PrivateFieldExpression(m) if !m.optional => &m.object,
        AstKind::CallExpression(c) if !c.optional => &c.callee,
        AstKind::StaticMemberExpression(_)
        | AstKind::ComputedMemberExpression(_)
        | AstKind::PrivateFieldExpression(_)
        | AstKind::CallExpression(_) => return true,
        _ => return false,
    };
    loop {
        expression = match expression {
            Expression::StaticMemberExpression(m) if !m.optional => &m.object,
            Expression::ComputedMemberExpression(m) if !m.optional => &m.object,
            Expression::PrivateFieldExpression(m) if !m.optional => &m.object,
            Expression::CallExpression(c) if !c.optional => &c.callee,
            Expression::StaticMemberExpression(_)
            | Expression::ComputedMemberExpression(_)
            | Expression::PrivateFieldExpression(_)
            | Expression::CallExpression(_) => return true,
            _ => return false,
        };
    }
}

fn is_expression(kind: &AstKind) -> bool {
    matches!(
        kind,
        AstKind::BinaryExpression(_)
            | AstKind::LogicalExpression(_)
            | AstKind::AssignmentExpression(_)
            | AstKind::UnaryExpression(_)
            | AstKind::UpdateExpression(_)
            | AstKind::BooleanLiteral(_)
            | AstKind::StringLiteral(_)
            | AstKind::TemplateLiteral(_)
            | AstKind::ArrayExpression(_)
            | AstKind::CallExpression(_)
            | AstKind::NewExpression(_)
            | AstKind::IdentifierReference(_)
            | AstKind::ThisExpression(_)
            | AstKind::NewTarget(_)
            | AstKind::ImportMeta(_)
            | AstKind::NumericLiteral(_)
            | AstKind::NullLiteral(_)
            | AstKind::BigIntLiteral(_)
            | AstKind::RegExpLiteral(_)
            | AstKind::ObjectExpression(_)
            | AstKind::StaticMemberExpression(_)
            | AstKind::ComputedMemberExpression(_)
            | AstKind::PrivateFieldExpression(_)
            | AstKind::ChainExpression(_)
            | AstKind::ConditionalExpression(_)
            | AstKind::SequenceExpression(_)
            | AstKind::AwaitExpression(_)
            | AstKind::YieldExpression(_)
            | AstKind::ArrowFunctionExpression(_)
            | AstKind::Function(_)
            | AstKind::TaggedTemplateExpression(_)
            | AstKind::PrivateInExpression(_)
            | AstKind::ImportExpression(_)
            | AstKind::TSSatisfiesExpression(_)
            | AstKind::TSTypeAssertion(_)
            | AstKind::JSXElement(_)
            | AstKind::JSXFragment(_)
    )
}

/// Applies edits (sorted, non-overlapping) to `source[start..end]`.
pub fn apply(source: &str, start: u32, end: u32, edits: &[Edit]) -> String {
    let mut out = String::new();
    let mut at = start;
    let mut sorted: Vec<&Edit> = edits.iter().collect();
    sorted.sort_by_key(|e| e.start);
    for edit in sorted {
        out.push_str(&source[at as usize..edit.start as usize]);
        out.push_str(&edit.text);
        at = edit.end;
    }

    out.push_str(&source[at as usize..end as usize]);
    out
}

fn collapse(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

fn comment_spans(program: &Program) -> Vec<Span> {
    let mut spans: Vec<Span> = program.comments.iter().map(|c| c.span).collect();
    spans.sort_by_key(|c| c.start);
    spans
}

/// Lines (1-based) whose mutants a `// mutate-disable-next-line [ids] [-- reason]` comment switches off.
fn suppressions(source: &str, program: &Program) -> Vec<(u32, Vec<String>)> {
    let lines = LineIndex::new(source);
    let mut out = Vec::new();
    for comment in program.comments.iter() {
        let raw = &source[comment.span.start as usize..comment.span.end as usize];
        let text = raw.strip_prefix("//").or_else(|| raw.strip_prefix("/*").map(|t| t.strip_suffix("*/").unwrap_or(t))).unwrap_or(raw);
        let Some(rest) = text.trim_start().strip_prefix("mutate-disable-next-line") else { continue };
        if !(rest.is_empty() || rest.starts_with(char::is_whitespace)) {
            continue;
        }

        let rest = rest.split("--").next().unwrap_or("");
        let mut patterns: Vec<String> =
            rest.split(|c: char| c.is_whitespace() || c == ',').filter(|p| !p.is_empty()).map(str::to_string).collect();
        if patterns.is_empty() {
            patterns.push("*".to_string());
        }

        out.push((lines.line_of(comment.span.end.saturating_sub(1)) + 1, patterns));
    }

    out
}

/// The comment that starts at `at`, if any. `comments` is sorted by start.
fn comment_at(comments: &[Span], at: u32) -> Option<Span> {
    comments.binary_search_by_key(&at, |c| c.start).ok().map(|i| comments[i])
}

/// Normalized content of a member (no whitespace or comments), hashed once per member, with the number of normalized
/// characters before each byte offset.
struct MemberText {
    content: String,
    before: Vec<u32>,
}

impl MemberText {
    fn new(source: &str, member: Span, comments: &[Span]) -> Self {
        let mut normalized = String::new();
        let mut before = vec![0u32; (member.end - member.start) as usize + 1];
        let mut count = 0u32;
        let mut at = member.start;
        while at < member.end {
            if let Some(comment) = comment_at(comments, at) {
                let to = comment.end.max(at + 1).min(member.end);
                before[(at - member.start) as usize..(to - member.start) as usize].fill(count);
                at = to;
                continue;
            }

            let c = source[at as usize..].chars().next().unwrap_or(' ');
            let width = c.len_utf8() as u32;
            before[(at - member.start) as usize..(at + width - member.start).min(member.end - member.start) as usize].fill(count);
            if !c.is_whitespace() {
                normalized.push(c);
                count += 1;
            }

            at += width;
        }

        before[(member.end - member.start) as usize] = count;
        Self { content: hex(&Sha256::digest(normalized.as_bytes()))[..16].to_string(), before }
    }
}

/// A stable key: the file, the enclosing member's path and normalized content (no whitespace or comments), the
/// mutator, and the mutant's position and length in that normalized content. Edits elsewhere and reformatting
/// leave it unchanged.
fn key_for(file_path: &str, found: &Found, member: &MemberText) -> String {
    let offset = |at: u32| member.before[(at.clamp(found.member.start, found.member.end) - found.member.start) as usize];
    let position = offset(found.start);
    let length = offset(found.end) - position;
    let mut hash = Sha256::new();
    for part in [file_path, &found.member_path, &member.content, found.id, &position.to_string(), &length.to_string()] {
        hash.update(format!("{}:{}", part.len(), part).as_bytes());
    }

    hex(&hash.finalize())[..32].to_string()
}

pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

/// Converts byte offsets to 1-based lines and columns, and to UTF-16 offsets (what JavaScript and .NET count).
pub struct LineIndex<'s> {
    source: &'s str,
    starts: Vec<u32>,
    /// The UTF-16 offset of each line start.
    starts_utf16: Vec<u32>,
}

impl<'s> LineIndex<'s> {
    pub fn new(source: &'s str) -> Self {
        let mut starts = vec![0];
        let bytes = source.as_bytes();
        let mut i = 0;
        while i < bytes.len() {
            match bytes[i] {
                b'\r' if bytes.get(i + 1) == Some(&b'\n') => {
                    starts.push(i as u32 + 2);
                    i += 1;
                }
                b'\n' | b'\r' => starts.push(i as u32 + 1),
                _ => {}
            }

            i += 1;
        }

        let mut starts_utf16 = Vec::with_capacity(starts.len());
        let mut total = 0;
        let mut previous = 0;
        for &start in &starts {
            total += utf16_len(&source[previous as usize..start as usize]);
            starts_utf16.push(total);
            previous = start;
        }

        Self { source, starts, starts_utf16 }
    }

    pub fn line_of(&self, offset: u32) -> u32 {
        match self.starts.binary_search(&offset) {
            Ok(i) => i as u32 + 1,
            Err(i) => i as u32,
        }
    }

    /// 1-based line and 1-based column in UTF-16 code units.
    pub fn position(&self, offset: u32) -> (u32, u32) {
        let line = self.line_of(offset);
        let start = self.starts[line as usize - 1];
        (line, utf16_len(&self.source[start as usize..offset as usize]) + 1)
    }

    pub fn utf16_offset(&self, offset: u32) -> u32 {
        let line = self.line_of(offset) as usize - 1;
        self.starts_utf16[line] + utf16_len(&self.source[self.starts[line] as usize..offset as usize])
    }
}

fn utf16_len(text: &str) -> u32 {
    text.chars().map(|c| c.len_utf16() as u32).sum()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ids(source: &str, file: &str) -> Vec<&'static str> {
        analyze(source, file, &|_| true).expect("parses").mutations.iter().map(|m| m.id).collect()
    }

    #[test]
    fn finds_operator_mutants_with_their_text() {
        let analysis = analyze("export function add(a, b) {\n  return a + b;\n}\n", "x.js", &|_| true).unwrap();
        let first = analysis.mutations.iter().find(|m| m.id != "block.removal").unwrap();
        assert_eq!((first.id, first.original_text.as_str(), first.replacement_text.as_str()), ("arith.plus-to-minus", "a + b", "a - b"));
    }

    #[test]
    fn keys_stay_the_same_when_unrelated_code_moves() {
        let key = |s: &str| analyze(s, "x.js", &|_| true).unwrap().mutations[0].key.clone();
        let before = key("export function add(a, b) {\n  return a + b;\n}\n");
        let after = key("// a comment\n\nconst unrelated = 1;\nexport function add(a, b) {\n  return a  +  b;\n}\n");
        assert_eq!(before, after);
    }

    #[test]
    fn skips_types_enums_imports_and_property_keys() {
        // The object itself is mutated; its key is not.
        assert_eq!(ids("import a from 'x'; type T = 'a'; enum E { A = 1 + 1 } const o = { 'k': 1 };", "x.ts"), ["object.to-empty"]);
    }

    #[test]
    fn skips_super_calls_and_require_paths() {
        // Only the constructor body as a whole: not super() on its own, nor the path.
        assert_eq!(ids("class A extends B { constructor() { super(); } } const fs = require('fs');", "x.js"), ["block.removal"]);
    }

    #[test]
    fn keeps_a_constructor_body_that_sets_fields_after_super() {
        let kept = |class: &str| !ids(class, "x.ts").contains(&"block.removal");
        assert!(kept("class A extends B { constructor(readonly n) { super(); } }"));
        assert!(kept("class A extends B { constructor(private n) { super(); f(); } }"));
        assert!(kept("class A extends B { n = f; constructor() { super(); } }"));
        assert!(!kept("class A extends B { static n = f; m; constructor() { super(); } }"));
        assert!(!kept("class A { n = f; constructor(readonly o) { f(); } }"));
        assert!(!kept("class A extends B { n = f; m() { f(); } }"));
    }

    #[test]
    fn suppression_names_mutator_groups() {
        let analysis = analyze("// mutate-disable-next-line arith.* -- reason\nconst a = (1 + 2) > 3;\n", "x.js", &|_| true).unwrap();
        let suppressed: Vec<(&str, bool)> = analysis.mutations.iter().map(|m| (m.id, m.suppressed)).collect();
        assert_eq!(
            suppressed,
            [
                ("rel.gt-to-ge", false),
                ("rel.gt-to-le", false),
                ("cond.to-true", false),
                ("cond.to-false", false),
                ("arith.plus-to-minus", true)
            ]
        );
    }

    #[test]
    fn optional_links_in_a_parenthesized_chain_belong_to_the_outer_chain() {
        assert_eq!(ids("const v = (a?.f())?.b;", "x.js"), ["optional.removal", "optional.removal"]);
        assert_eq!(ids("const v = (a?.b)?.c;", "x.js"), ["optional.removal", "optional.removal"]);
    }

    #[test]
    fn an_arrow_body_that_is_a_chain_or_an_import_gives_undefined() {
        assert_eq!(
            ids("const f = () => a?.b; const g = () => import(p);", "x.js"),
            ["optional.removal", "arrow.to-undefined", "arrow.to-undefined"]
        );
    }

    #[test]
    fn regex_literals_and_regexp_string_patterns_are_mutated() {
        let source = "const a = /^a+$/g;\nconst b = new RegExp(\"\\\\d+\", \"y\");\nconst c = RegExp('x?');\nconst d = new RegExp('a+', f);\nconst e = other('a+');\n";
        let analysis = analyze(source, "x.js", &|_| true).unwrap();
        let removed: Vec<&str> =
            analysis.mutations.iter().filter(|m| m.id == "regex.quantifier-removal").map(|m| m.replacement_text.as_str()).collect();
        assert_eq!(removed, ["/^a$/g", "\"\\\\d\"", "'x'"]);
    }

    #[test]
    fn utf16_positions_match_javascript() {
        let lines = LineIndex::new("const s = '😀'; a + b");
        assert_eq!(lines.position(18), (1, 17));
        assert_eq!(lines.utf16_offset(18), 16);
    }
}
