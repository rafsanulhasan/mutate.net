//! Finds the mutants of one Rust source file with syn. Nothing is reprinted: every mutant is a text edit on the
//! original source, so the instrumented file keeps the original's lines, and compiler errors can be traced back
//! to the mutant that caused them.

use std::collections::{HashMap, HashSet};

use proc_macro2::{LineColumn, Span};
use sha2::{Digest, Sha256};
use syn::spanned::Spanned;
use syn::visit::{self, Visit};

use crate::mutators;
use crate::reactive::{self, Change};

/// How a site holds its mutants in the instrumented code.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SiteKind {
    /// An expression: `(if is(1) { mutant } else if is(2) { ... } else { original })`.
    Expr,
    /// Text inserted at `start` (= `end`): a guarded early return, or a match guard that removes the arm.
    Insert,
    /// A match guard that removes its arm: `(!is(1) && (original))`.
    GuardRemoval,
}

pub struct Site {
    pub kind: SiteKind,
    pub start: usize,
    pub end: usize,
}

pub struct Mutation {
    pub id: &'static str,
    pub site: usize,
    /// The span the report shows (byte offsets in the source).
    pub start: usize,
    pub end: usize,
    /// The mutant's code: the expression for an Expr site, the returned value for a function body.
    pub code: String,
    pub original_text: String,
    pub replacement_text: String,
    pub key: String,
}

pub struct Analysis {
    pub source: String,
    pub sites: Vec<Site>,
    /// Sorted by position.
    pub mutations: Vec<Mutation>,
    /// True when the file declares `#![no_std]`.
    pub no_std: bool,
}

pub fn analyze(source: &str, file_path: &str, enabled: &dyn Fn(&str) -> bool) -> Result<Analysis, String> {
    let file = syn::parse_file(source).map_err(|e| {
        let start = e.span().start();
        format!("{}:{}: {e}", start.line, start.column + 1)
    })?;
    let no_std = file.attrs.iter().any(|a| matches!(a.style, syn::AttrStyle::Inner(_)) && a.path().is_ident("no_std"));
    let mut walker = Walker {
        source,
        file_path,
        enabled,
        lines: LineStarts::new(source),
        sites: Vec::new(),
        mutations: Vec::new(),
        active: false,
        path: Vec::new(),
        member: (0, 0),
        member_path: String::new(),
        generics: Vec::new(),
        expressions: HashMap::new(),
        reactive: reactive::used(source),
    };
    walker.visit_file(&file);
    let Walker { sites, mut mutations, .. } = walker;
    // Source order; mutants of one site keep the order they were made in.
    mutations.sort_by_key(|m| m.start);
    Ok(Analysis { source: source.to_string(), sites, mutations, no_std })
}

/// Converts proc-macro2 line/column positions (1-based lines, 0-based columns in characters) to byte offsets.
struct LineStarts {
    starts: Vec<usize>,
}

impl LineStarts {
    fn new(source: &str) -> Self {
        let mut starts = vec![0];
        starts.extend(source.match_indices('\n').map(|(i, _)| i + 1));
        Self { starts }
    }

    fn offset(&self, source: &str, at: LineColumn) -> usize {
        let start = self.starts[(at.line - 1).min(self.starts.len() - 1)];
        source[start..].char_indices().nth(at.column).map_or(source.len(), |(i, _)| start + i)
    }
}

struct Walker<'a> {
    source: &'a str,
    file_path: &'a str,
    enabled: &'a dyn Fn(&str) -> bool,
    lines: LineStarts,
    sites: Vec<Site>,
    mutations: Vec<Mutation>,
    /// True inside a function body that may be mutated.
    active: bool,
    /// Module and type names around the current item.
    path: Vec<String>,
    /// The enclosing function's span and path, for the mutant keys.
    member: (usize, usize),
    member_path: String,
    /// Type parameters in scope.
    generics: Vec<HashSet<String>>,
    /// The Expr sites by their span: a closure's body can be an operator with mutants of its own.
    expressions: HashMap<(usize, usize), usize>,
    /// True when the file uses a library of streams.
    reactive: bool,
}

impl Walker<'_> {
    fn range(&self, span: Span) -> (usize, usize) {
        (self.lines.offset(self.source, span.start()), self.lines.offset(self.source, span.end()))
    }

    fn site(&mut self, kind: SiteKind, start: usize, end: usize) -> usize {
        if kind == SiteKind::Expr {
            if let Some(&site) = self.expressions.get(&(start, end)) {
                return site;
            }

            self.expressions.insert((start, end), self.sites.len());
        }

        self.sites.push(Site { kind, start, end });
        self.sites.len() - 1
    }

    #[allow(clippy::too_many_arguments)]
    fn add(&mut self, id: &'static str, site: usize, start: usize, end: usize, code: String, replacement_text: String) {
        let original_text = self.source[start..end].to_string();
        let key = self.key(id, start, end, &code);
        self.mutations.push(Mutation { id, site, start, end, code, original_text, replacement_text, key });
    }

    /// A stable key: the file, the function's path and text (whitespace ignored), the mutator, the mutant's
    /// position in the function (non-whitespace characters before it) and its code.
    fn key(&self, id: &str, start: usize, end: usize, code: &str) -> String {
        let (member_start, member_end) = self.member;
        let solid = |text: &str| text.chars().filter(|c| !c.is_whitespace()).count();
        let content = collapse(&self.source[member_start..member_end]);
        let position = solid(&self.source[member_start..start.max(member_start)]).to_string();
        let length = solid(&self.source[start..end]).to_string();
        let mut hash = Sha256::new();
        for part in [self.file_path, &self.member_path, &content, id, &position, &length, code] {
            hash.update(format!("{}:{}", part.len(), part).as_bytes());
        }

        hex(&hash.finalize())[..32].to_string()
    }

    fn is_generic(&self, name: &str) -> bool {
        self.generics.iter().any(|g| g.contains(name))
    }

    fn function(&mut self, name: &str, attrs: &[syn::Attribute], sig: &syn::Signature, block: &syn::Block, span: Span) {
        if skipped(attrs) || sig.constness.is_some() {
            return;
        }

        let saved = (self.active, self.member, std::mem::take(&mut self.member_path));
        self.member = self.range(span);
        self.member_path = self.path.iter().map(String::as_str).chain([name]).collect::<Vec<_>>().join("::");
        self.generics.push(generic_names(&sig.generics));

        if (self.enabled)(mutators::FN_VALUE) {
            let values = match &sig.output {
                syn::ReturnType::Default => vec!["()".to_string()],
                syn::ReturnType::Type(_, ty) => self.values(ty),
            };
            let (start, end) = self.range(block.span());
            let unit_and_empty = values == ["()"] && block.stmts.is_empty();
            if !values.is_empty() && !unit_and_empty && end > start {
                let site = self.site(SiteKind::Insert, start + 1, start + 1);
                for value in values {
                    let shown = format!("{{ {value} }}");
                    self.add(mutators::FN_VALUE, site, start, end, value, shown);
                }
            }
        }

        if let Some(state) = self.reduced_state(name, sig).filter(|_| (self.enabled)(mutators::IGNORE_ACTION)) {
            let (start, end) = self.range(block.span());
            if end > start && self.source[start + 1..end - 1].trim() != state {
                let site = self.site(SiteKind::Insert, start + 1, start + 1);
                self.add(mutators::IGNORE_ACTION, site, start, end, state.clone(), format!("{{ {state} }}"));
            }
        }

        self.active = true;
        self.visit_block(block);
        self.generics.pop();
        (self.active, self.member, self.member_path) = saved;
    }

    /// The state parameter of a reducer: `self` in Yew's `Reducible::reduce(self: Rc<Self>, action) -> Rc<Self>`, the
    /// second one in Yewdux's `Reducer<S>::apply(self, state: Rc<S>) -> Rc<S>`.
    fn reduced_state(&self, name: &str, sig: &syn::Signature) -> Option<String> {
        let item = self.path.last()?;
        let index = match name {
            "reduce" if item.starts_with("<impl Reducible for ") => 0,
            "apply" if item.starts_with("<impl Reducer for ") => 1,
            _ => return None,
        };
        let syn::ReturnType::Type(_, result) = &sig.output else { return None };
        let (state, ty) = match sig.inputs.iter().nth(index)? {
            syn::FnArg::Receiver(r) => ("self".to_string(), &r.ty),
            syn::FnArg::Typed(p) => match &*p.pat {
                syn::Pat::Ident(i) => (i.ident.to_string(), &p.ty),
                _ => return None,
            },
        };
        (self.source_of(ty) == self.source_of(result)).then_some(state)
    }

    fn source_of(&self, node: &impl Spanned) -> String {
        let (start, end) = self.range(node.span());
        collapse(&self.source[start..end])
    }

    /// Values of a return type that a function body can be replaced with; empty when none is safe to build.
    fn values(&self, ty: &syn::Type) -> Vec<String> {
        match ty {
            syn::Type::Tuple(t) if t.elems.is_empty() => vec!["()".into()],
            syn::Type::Paren(p) => self.values(&p.elem),
            syn::Type::Group(g) => self.values(&g.elem),
            syn::Type::Reference(r) if r.mutability.is_none() => match &*r.elem {
                syn::Type::Path(p) if p.qself.is_none() && p.path.is_ident("str") => vec!["\"\"".into(), "\"xyzzy\"".into()],
                syn::Type::Slice(_) => vec!["&[]".into()],
                // Only constants are promoted to 'static references.
                syn::Type::Path(p) if p.qself.is_none() && primitive(p).is_some() => {
                    primitive(p).unwrap().iter().map(|v| format!("&{v}")).collect()
                }
                _ => vec![],
            },
            syn::Type::Path(p) if p.qself.is_none() => {
                let Some(last) = p.path.segments.last() else { return vec![] };
                let name = last.ident.to_string();
                if p.path.segments.len() == 1 && self.is_generic(&name) {
                    return vec![];
                }

                if let Some(values) = primitive(p) {
                    return values.iter().map(|v| v.to_string()).collect();
                }

                let inner = || first_type_argument(last).map(|t| self.values(t)).unwrap_or_default();
                match name.as_str() {
                    "String" => vec!["String::new()".into(), "\"xyzzy\".into()".into()],
                    "Option" => std::iter::once("None".to_string()).chain(inner().into_iter().map(|v| format!("Some({v})"))).collect(),
                    "Vec" => std::iter::once("vec![]".to_string()).chain(inner().into_iter().map(|v| format!("vec![{v}]"))).collect(),
                    "Box" | "Rc" | "Arc" => inner().into_iter().map(|v| format!("{name}::new({v})")).collect(),
                    "Result" => inner().into_iter().map(|v| format!("Ok({v})")).collect(),
                    _ => vec!["Default::default()".into()],
                }
            }
            syn::Type::Array(_) | syn::Type::Tuple(_) => vec!["Default::default()".into()],
            _ => vec![],
        }
    }

    fn binary(&mut self, e: &syn::ExprBinary) {
        let op = binary_text(&e.op);
        let Some(swap) = mutators::BINARY.iter().find(|s| s.from == op) else { return };
        let (start, end) = self.range(e.span());
        let (op_start, op_end) = self.range(e.op.span());
        let enabled: Vec<_> = swap.to.iter().filter(|(_, id)| (self.enabled)(id)).collect();
        if enabled.is_empty() || op_start < start || op_end > end {
            return;
        }

        let site = self.site(SiteKind::Expr, start, end);
        for (to, id) in enabled {
            let code = format!("{}{}{}", &self.source[start..op_start], to, &self.source[op_end..end]);
            self.add(id, site, start, end, code.clone(), code);
        }
    }

    fn unary(&mut self, e: &syn::ExprUnary) {
        let id = match e.op {
            syn::UnOp::Not(_) => mutators::NOT_REMOVAL,
            syn::UnOp::Neg(_) => mutators::NEGATE_REMOVAL,
            _ => return,
        };
        if !(self.enabled)(id) {
            return;
        }

        let (start, end) = self.range(e.span());
        let (inner_start, inner_end) = self.range(e.expr.span());
        let code = self.source[inner_start..inner_end].to_string();
        let site = self.site(SiteKind::Expr, start, end);
        self.add(id, site, start, end, code.clone(), code);
    }

    /// An operator of a stream: what it is given changes, so that it lets everything through.
    fn operator(&mut self, e: &syn::ExprMethodCall) {
        let method = e.method.to_string();
        if method == "error"
            && e.args.len() == 1
            && is_observer(&e.receiver)
            && (self.enabled)(reactive::ERROR_TO_COMPLETED)
        {
            let (start, end) = self.range(e.span());
            let code = format!(
                "{}complete()",
                &self.source[start..self.range(e.method.span()).0]
            );
            let site = self.site(SiteKind::Expr, start, end);
            self.add(
                reactive::ERROR_TO_COMPLETED,
                site,
                start,
                end,
                code.clone(),
                code,
            );
            return;
        }

        let (Some((id, change)), Some(argument)) = (reactive::operator(&method), e.args.first())
        else {
            return;
        };
        let (at, code) = match (change, argument) {
            // futures' filter wants a future: `|x| ready(p(x))` has a mutant in it, an async block has no type to match.
            (Change::Body("true"), syn::Expr::Closure(closure)) => match &*closure.body {
                syn::Expr::Call(call) if ends_with_ready(&call.func) && call.args.len() == 1 => (call.args[0].span(), "true"),
                syn::Expr::Async(_) => return,
                body => (body.span(), "true"),
            },
            (Change::Body(code), syn::Expr::Closure(closure)) => (closure.body.span(), code),
            (Change::Argument(code), _) => (argument.span(), code),
            (Change::Literal(code), syn::Expr::Macro(_) | syn::Expr::Lit(_)) => {
                (argument.span(), code)
            }
            _ => return,
        };
        let (start, end) = self.range(at);
        if !(self.enabled)(id) || self.source[start..end] == *code {
            return;
        }

        let site = self.site(SiteKind::Expr, start, end);
        self.add(id, site, start, end, code.into(), code.into());
    }

    fn boolean(&mut self, value: bool, span: Span) {
        let (id, code) = if value { (mutators::TRUE_TO_FALSE, "false") } else { (mutators::FALSE_TO_TRUE, "true") };
        if !(self.enabled)(id) {
            return;
        }

        let (start, end) = self.range(span);
        let site = self.site(SiteKind::Expr, start, end);
        self.add(id, site, start, end, code.into(), code.into());
    }

    fn arms(&mut self, e: &syn::ExprMatch) {
        let wildcard = |arm: &syn::Arm| arm.guard.is_none() && matches!(arm.pat, syn::Pat::Wild(_));
        // One behind #[cfg] may not be there, and then the other arms have to cover everything.
        let has_wildcard = e.arms.iter().any(|arm| wildcard(arm) && !arm.attrs.iter().any(|a| a.path().is_ident("cfg")));
        for arm in &e.arms {
            let (arm_start, arm_end) = self.range(arm.span());
            if has_wildcard && !wildcard(arm) && (self.enabled)(mutators::ARM_REMOVAL) {
                let site = match &arm.guard {
                    Some((_, guard)) => {
                        let (start, end) = self.range(guard.span());
                        self.site(SiteKind::GuardRemoval, start, end)
                    }
                    None => {
                        let (_, at) = self.range(arm.pat.span());
                        self.site(SiteKind::Insert, at, at)
                    }
                };
                self.add(mutators::ARM_REMOVAL, site, arm_start, arm_end, String::new(), String::new());
            }

            if let Some((_, guard)) = &arm.guard {
                let (start, end) = self.range(guard.span());
                let enabled: Vec<_> = [(mutators::GUARD_TO_TRUE, "true"), (mutators::GUARD_TO_FALSE, "false")]
                    .into_iter()
                    .filter(|(id, _)| (self.enabled)(id))
                    .collect();
                if !enabled.is_empty() {
                    let site = self.site(SiteKind::Expr, start, end);
                    for (id, code) in enabled {
                        self.add(id, site, start, end, code.into(), code.into());
                    }
                }
            }
        }
    }
}

impl<'ast> Visit<'ast> for Walker<'_> {
    fn visit_item_fn(&mut self, f: &'ast syn::ItemFn) {
        self.function(&f.sig.ident.to_string(), &f.attrs, &f.sig, &f.block, f.span());
    }

    fn visit_impl_item_fn(&mut self, f: &'ast syn::ImplItemFn) {
        self.function(&f.sig.ident.to_string(), &f.attrs, &f.sig, &f.block, f.span());
    }

    fn visit_trait_item_fn(&mut self, f: &'ast syn::TraitItemFn) {
        if let Some(block) = &f.default {
            self.function(&f.sig.ident.to_string(), &f.attrs, &f.sig, block, f.span());
        }
    }

    fn visit_item_mod(&mut self, m: &'ast syn::ItemMod) {
        if skipped(&m.attrs) {
            return;
        }

        self.path.push(m.ident.to_string());
        visit::visit_item_mod(self, m);
        self.path.pop();
    }

    fn visit_item_impl(&mut self, i: &'ast syn::ItemImpl) {
        if skipped(&i.attrs) {
            return;
        }

        let name = match &*i.self_ty {
            syn::Type::Path(p) => p.path.segments.last().map_or("?".into(), |s| s.ident.to_string()),
            _ => "?".into(),
        };
        let name = match &i.trait_ {
            Some((_, t, _)) => format!("<impl {} for {name}>", t.segments.last().map_or("?".into(), |s| s.ident.to_string())),
            None => name,
        };
        self.path.push(name);
        self.generics.push(generic_names(&i.generics));
        for item in &i.items {
            self.visit_impl_item(item);
        }

        self.generics.pop();
        self.path.pop();
    }

    fn visit_item_trait(&mut self, t: &'ast syn::ItemTrait) {
        if skipped(&t.attrs) {
            return;
        }

        self.path.push(t.ident.to_string());
        self.generics.push(generic_names(&t.generics));
        for item in &t.items {
            self.visit_trait_item(item);
        }

        self.generics.pop();
        self.path.pop();
    }

    // Constant contexts cannot call the runtime switch, and types, patterns, attributes and macro bodies hold no
    // code to mutate.
    fn visit_item_const(&mut self, _: &'ast syn::ItemConst) {}
    fn visit_item_static(&mut self, _: &'ast syn::ItemStatic) {}
    fn visit_impl_item_const(&mut self, _: &'ast syn::ImplItemConst) {}
    fn visit_trait_item_const(&mut self, _: &'ast syn::TraitItemConst) {}
    fn visit_expr_const(&mut self, _: &'ast syn::ExprConst) {}
    fn visit_variant(&mut self, _: &'ast syn::Variant) {}
    fn visit_type(&mut self, _: &'ast syn::Type) {}
    fn visit_pat(&mut self, _: &'ast syn::Pat) {}
    fn visit_attribute(&mut self, _: &'ast syn::Attribute) {}
    fn visit_macro(&mut self, _: &'ast syn::Macro) {}
    fn visit_generic_argument(&mut self, _: &'ast syn::GenericArgument) {}

    fn visit_expr_repeat(&mut self, e: &'ast syn::ExprRepeat) {
        // The length is a constant.
        self.visit_expr(&e.expr);
    }

    fn visit_expr_binary(&mut self, e: &'ast syn::ExprBinary) {
        if self.active {
            self.binary(e);
        }

        visit::visit_expr_binary(self, e);
    }

    fn visit_expr_method_call(&mut self, e: &'ast syn::ExprMethodCall) {
        if self.active && self.reactive {
            self.operator(e);
        }

        visit::visit_expr_method_call(self, e);
    }

    fn visit_expr_unary(&mut self, e: &'ast syn::ExprUnary) {
        if self.active {
            self.unary(e);
        }

        visit::visit_expr_unary(self, e);
    }

    fn visit_expr_lit(&mut self, e: &'ast syn::ExprLit) {
        if let (true, syn::Lit::Bool(b)) = (self.active, &e.lit) {
            self.boolean(b.value, e.span());
        }
    }

    fn visit_expr_match(&mut self, e: &'ast syn::ExprMatch) {
        if self.active {
            self.arms(e);
        }

        visit::visit_expr_match(self, e);
    }
}

fn ends_with_ready(function: &syn::Expr) -> bool {
    matches!(function, syn::Expr::Path(p) if p.path.segments.last().is_some_and(|s| s.ident == "ready"))
}

/// observer, subscriber and something_subject: log.error(e) is something else.
fn is_observer(receiver: &syn::Expr) -> bool {
    let name = match receiver {
        syn::Expr::Path(p) => p.path.segments.last().map(|s| s.ident.to_string()),
        syn::Expr::Field(f) => match &f.member {
            syn::Member::Named(name) => Some(name.to_string()),
            syn::Member::Unnamed(_) => None,
        },
        syn::Expr::MethodCall(call) if call.method == "clone" => {
            return is_observer(&call.receiver);
        }
        _ => None,
    };
    name.is_some_and(|n| {
        ["observer", "subscriber", "subject"]
            .iter()
            .any(|end| n.ends_with(end))
    })
}

/// True for items the run leaves alone: tests, `#[cfg(test)]` code and `#[mutants::skip]`.
fn skipped(attrs: &[syn::Attribute]) -> bool {
    attrs.iter().any(|a| {
        let path = a.path();
        let last = path.segments.last().map(|s| s.ident.to_string()).unwrap_or_default();
        let tokens = match &a.meta {
            syn::Meta::List(list) => list.tokens.to_string().replace(' ', ""),
            _ => String::new(),
        };
        last == "test"
            || (path.is_ident("cfg") && tokens == "test")
            || (last == "skip" && path.segments.len() == 2)
            || (path.is_ident("cfg_attr") && tokens.contains("mutants::skip"))
    })
}

/// The first and last lines of the tests and `#[cfg(test)]` items of a file, which coverage leaves out.
pub fn test_lines(source: &str) -> Result<Vec<[usize; 2]>, String> {
    #[derive(Default)]
    struct Tests(Vec<[usize; 2]>);
    impl Tests {
        fn add(&mut self, attrs: &[syn::Attribute], item: &impl Spanned) -> bool {
            let test = attrs.iter().any(|a| match &a.meta {
                syn::Meta::Path(path) => path.segments.last().is_some_and(|s| s.ident == "test"),
                syn::Meta::List(list) => list.path.is_ident("cfg") && list.tokens.to_string() == "test",
                syn::Meta::NameValue(_) => false,
            });
            if test {
                self.0.push([item.span().start().line, item.span().end().line]);
            }

            test
        }
    }

    impl<'ast> Visit<'ast> for Tests {
        fn visit_item_mod(&mut self, item: &'ast syn::ItemMod) {
            if !self.add(&item.attrs, item) {
                visit::visit_item_mod(self, item);
            }
        }

        fn visit_item_fn(&mut self, item: &'ast syn::ItemFn) {
            self.add(&item.attrs, item);
        }

        fn visit_item_impl(&mut self, item: &'ast syn::ItemImpl) {
            if !self.add(&item.attrs, item) {
                visit::visit_item_impl(self, item);
            }
        }

        fn visit_impl_item_fn(&mut self, item: &'ast syn::ImplItemFn) {
            self.add(&item.attrs, item);
        }
    }

    let file = syn::parse_file(source).map_err(|e| format!("{}: {e}", e.span().start().line))?;
    let mut tests = Tests::default();
    tests.visit_file(&file);
    Ok(tests.0)
}

fn generic_names(generics: &syn::Generics) -> HashSet<String> {
    generics.type_params().map(|p| p.ident.to_string()).collect()
}

fn first_type_argument(segment: &syn::PathSegment) -> Option<&syn::Type> {
    match &segment.arguments {
        syn::PathArguments::AngleBracketed(args) => args.args.iter().find_map(|a| match a {
            syn::GenericArgument::Type(t) => Some(t),
            _ => None,
        }),
        _ => None,
    }
}

fn primitive(p: &syn::TypePath) -> Option<&'static [&'static str]> {
    let ident = p.path.get_ident()?.to_string();
    Some(match ident.as_str() {
        "bool" => &["true", "false"],
        "i8" | "i16" | "i32" | "i64" | "i128" | "isize" => &["0", "1", "-1"],
        "u8" | "u16" | "u32" | "u64" | "u128" | "usize" => &["0", "1"],
        "f32" | "f64" => &["0.0", "1.0", "-1.0"],
        "char" => &["'\\0'", "'x'"],
        _ => return None,
    })
}

fn binary_text(op: &syn::BinOp) -> &'static str {
    use syn::BinOp::*;
    match op {
        Add(_) => "+",
        Sub(_) => "-",
        Mul(_) => "*",
        Div(_) => "/",
        Rem(_) => "%",
        And(_) => "&&",
        Or(_) => "||",
        BitXor(_) => "^",
        BitAnd(_) => "&",
        BitOr(_) => "|",
        Shl(_) => "<<",
        Shr(_) => ">>",
        Eq(_) => "==",
        Lt(_) => "<",
        Le(_) => "<=",
        Ne(_) => "!=",
        Ge(_) => ">=",
        Gt(_) => ">",
        AddAssign(_) => "+=",
        SubAssign(_) => "-=",
        MulAssign(_) => "*=",
        DivAssign(_) => "/=",
        RemAssign(_) => "%=",
        BitXorAssign(_) => "^=",
        BitAndAssign(_) => "&=",
        BitOrAssign(_) => "|=",
        ShlAssign(_) => "<<=",
        ShrAssign(_) => ">>=",
        _ => "",
    }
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
        analyze(source, "src/lib.rs", &|_| true).expect("parses").mutations.iter().map(|m| (m.id, m.code.clone())).collect()
    }

    #[test]
    fn finds_the_lines_of_tests() {
        let source = "fn a() {}\n#[cfg(test)]\nmod tests {\n    #[test]\n    fn t() {}\n}\nmod m {\n    #[tokio::test]\n    async fn u() {}\n    #[doc = \"x\"]\n    fn b() {}\n}\n#[cfg(test)]\nimpl A {\n}\nimpl A {\n    #[cfg(test)]\n    fn c() {}\n    #[inline]\n    fn d() {}\n}\n#[cfg(not(test))]\nfn e() {}";
        assert_eq!(test_lines(source), Ok(vec![[2, 6], [8, 9], [13, 15], [17, 18]]));
        assert!(test_lines("fn a() {}\nfn (").is_err_and(|e| e.starts_with("2: ")));
    }

    #[test]
    fn swaps_operators() {
        let ids: Vec<_> = found("fn f(a: i32, b: i32) { let _ = a + b; }").into_iter().filter(|(id, _)| id.starts_with("arith")).collect();
        assert_eq!(ids, [("arith.plus-to-minus", "a - b".to_string()), ("arith.plus-to-mul", "a * b".to_string())]);
    }

    #[test]
    fn replaces_bodies_by_return_type() {
        let values = |ret: &str| -> Vec<String> {
            found(&format!("fn f() -> {ret} {{ todo() }}")).into_iter().filter(|(id, _)| *id == mutators::FN_VALUE).map(|(_, c)| c).collect()
        };
        assert_eq!(values("bool"), ["true", "false"]);
        assert_eq!(values("u8"), ["0", "1"]);
        assert_eq!(values("Option<i32>"), ["None", "Some(0)", "Some(1)", "Some(-1)"]);
        assert_eq!(values("Result<(), String>"), ["Ok(())"]);
        assert_eq!(values("&str"), ["\"\"", "\"xyzzy\""]);
        assert_eq!(values("impl Iterator<Item = u8>"), Vec::<String>::new());
        assert_eq!(values("Self"), ["Default::default()"]);
    }

    #[test]
    fn skips_generic_returns() {
        assert!(found("fn f<T: Default>() -> T { T::default() }").is_empty());
    }

    #[test]
    fn reducers_ignore_their_action() {
        let states = |source: &str| -> Vec<String> {
            found(source).into_iter().filter(|(id, _)| *id == mutators::IGNORE_ACTION).map(|(_, c)| c).collect()
        };
        assert_eq!(
            states("impl Reducible for Counter { type Action = A; fn reduce(self: Rc<Self>, a: A) -> Rc<Self> { Rc::new(next(&self, a)) } }"),
            ["self"]
        );
        assert_eq!(
            states("impl yewdux::Reducer<Counter> for Add { fn apply(self, mut state: Rc<Counter>) -> Rc<Counter> { add(&mut state); state } }"),
            ["state"]
        );
        assert!(states("impl Reducer<Counter> for Nothing { fn apply(self, state: Rc<Counter>) -> Rc<Counter> { state } }").is_empty());
        assert!(states("impl Counter { fn reduce(self: Rc<Self>, a: A) -> Rc<Self> { Rc::new(next(&self, a)) } }").is_empty());
        assert!(states("impl Reducer<Text> for Join { fn apply(self, words: Vec<String>) -> String { words.join(self.0) } }").is_empty());
    }

    #[test]
    fn leaves_tests_and_constants_alone() {
        let source = "const N: usize = 1 + 2;\n#[cfg(test)]\nmod tests { fn t() -> bool { 1 < 2 } }\n#[test]\nfn x() { assert!(1 + 1 == 2); }\nconst fn c() -> u8 { 1 + 1 }";
        assert!(found(source).is_empty());
    }

    #[test]
    fn skips_empty_unit_functions() {
        assert!(found("fn f() {}").is_empty());
        assert_eq!(found("fn f() { g(); }"), [(mutators::FN_VALUE, "()".to_string())]);
    }

    #[test]
    fn removes_arms_only_before_a_wildcard() {
        let ids = |source: &str| found(source).into_iter().filter(|(id, _)| id.starts_with("match.arm")).count();
        assert_eq!(ids("fn f(x: u8) { match x { 1 => a(), 2 if b() => a(), _ => c() } }"), 2);
        assert_eq!(ids("fn f(x: bool) { match x { true => a(), false => c() } }"), 0);
        assert_eq!(ids("fn f(x: u8) { match x { 0 => a(), 1..=255 => c(), #[cfg(old)] _ => d() } }"), 0);
        assert_eq!(ids("fn f(x: u8) { match x { 0 => a(), #[allow(x)] _ => d() } }"), 1);
    }

    #[test]
    fn changes_what_stream_operators_are_given() {
        let rx = |head: &str, body: &str| -> Vec<(&'static str, String)> {
            found(&format!("{head}\nfn f() {{ {body} }}"))
                .into_iter()
                .filter(|(id, _)| id.starts_with("rx."))
                .collect()
        };
        let rxrust = "use rxrust::prelude::*;";
        let mutant = |id: &'static str, code: &str| (id, code.to_string());
        assert_eq!(
            rx(rxrust, "a.filter(|x| x > 1).take(n);"),
            [
                mutant("rx.remove-filter", "true"),
                mutant("rx.remove-take", "usize::MAX")
            ]
        );
        assert_eq!(
            rx(rxrust, "a.skip(0).filter(is_odd).start_with(values);"),
            []
        );
        assert_eq!(
            rx(rxrust, "subject.clone().error(e); log.error(e);"),
            [mutant(
                "rx.error-to-completed",
                "subject.clone().complete()"
            )]
        );
        assert_eq!(
            rx("use futures::StreamExt;", "a.inspect(|x| see(x));"),
            [mutant("rx.remove-tap", "()")]
        );
        assert_eq!(rx("use futures::StreamExt;", "a.filter(|x| ready(x > 1)).filter(|x| async { x > 1 });"), [mutant("rx.remove-filter", "true")]);
        assert_eq!(rx("", "a.iter().filter(|x| x > 1).take(2);"), []);
    }

    #[test]
    fn a_closure_body_with_two_kinds_of_mutants_is_one_site() {
        let analysis = analyze(
            "use rxrust::prelude::*;\nfn f() { a.filter(|x| x == 1); }",
            "src/lib.rs",
            &|_| true,
        )
        .unwrap();
        let sites: Vec<_> = analysis
            .mutations
            .iter()
            .filter(|m| m.original_text == "x == 1")
            .map(|m| m.site)
            .collect();
        assert_eq!(sites.len(), 2);
        assert_eq!(sites[0], sites[1]);
    }

    #[test]
    fn keys_ignore_code_elsewhere() {
        let key = |source: &str| analyze(source, "src/lib.rs", &|_| true).unwrap().mutations.iter().find(|m| m.id == "arith.plus-to-minus").unwrap().key.clone();
        assert_eq!(key("fn f(a: i32) -> i32 { a + 1 }"), key("fn g() {}\n\nfn f(a: i32) -> i32 {\n    a + 1\n}"));
        assert_ne!(key("fn f(a: i32) -> i32 { a + 1 }"), key("fn f(a: i32) -> i32 { a + 2 }"));
    }
}
