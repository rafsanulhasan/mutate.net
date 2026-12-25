//! Places every mutant of a file in its source at once (mutant schemata), as text: an expression becomes
//! `(__mutate$.is(3) ? (a - b) : (a + b))` and a removed statement becomes `{if (!(__mutate$.is(5))) {call();}}`.
//! Only the active mutant's branch runs, so one instrumented file serves every mutant. The original text is kept
//! as written (types, comments and formatting included); only the mutant branches add text.

use crate::analyze::{Analysis, Edit, Mutation, SiteKind};

pub const RUNTIME_NAME: &str = "__mutate$";

/// The runtime switch, the same as the Babel engine's: shared through globalThis so every module in a worker sees the
/// same active mutant. It is put on the first line, without a line break, so line numbers stay the same.
pub const RUNTIME_PRELUDE: &str = "var __mutate$ = (globalThis.__mutate$ ??= (() => { const p = globalThis.process, e = p?.env ?? {}, number = (v) => Number(v ?? 0) || 0, limit = number(e.MUTATE_HIT_LIMIT), folder = e.MUTATE_COUNTS, counts = new Map(); let fs = folder ? p.getBuiltinModule?.('fs') : undefined; const file = p?.pid + '-' + p?.hrtime?.().join('-'), write = (name, text) => { try { fs.appendFileSync(folder + '/' + name, text); return true; } catch { fs = undefined; return false; } }; const s = { active: number(e.MUTATE_ACTIVE_MUTANT), is(id) { if (fs && (limit === 0 || id === s.active)) { const n = (counts.get(id) ?? 0) + 1; counts.set(id, n); if (limit === 0) { if (n > 7 && (n & (n - 1)) === 0) write(file, id + ' ' + n + ' '); } else if (n > limit && write('limit', '')) throw new Error('mutate.net: the active mutant ran more often than its hit limit allows (likely an endless loop).'); } return id === s.active; } }; return s; })());";

/// A place in the source with the mutants that replace it, and the places nested inside it.
struct Site<'m> {
    kind: SiteKind,
    start: u32,
    end: u32,
    mutants: Vec<(&'m Mutation, u32)>,
    children: Vec<Site<'m>>,
}

/// Returns the instrumented source. `id_of(index)` gives the runtime id of `analysis.mutations[index]`.
pub fn place(analysis: &Analysis, id_of: &dyn Fn(usize) -> u32) -> String {
    let source = analysis.source.as_str();
    let mut placed: Vec<(&Mutation, u32)> =
        analysis.mutations.iter().enumerate().filter(|(_, m)| !m.suppressed).map(|(i, m)| (m, id_of(i))).collect();
    // Outer places first: by start, then the longer span, then a statement before the expression it holds.
    placed.sort_by(|(a, _), (b, _)| a.start.cmp(&b.start).then(b.end.cmp(&a.end)).then(a.kind.cmp(&b.kind)));

    let roots = build_tree(placed);
    let len = source.len() as u32;
    let body = render(source, 0, len, &roots, &[], false);

    // The prelude goes after a hashbang and the directive prologue ("use strict" must stay first).
    let at = analysis.prelude_at as usize;
    let mut out = String::with_capacity(body.len() + RUNTIME_PRELUDE.len() + 1);
    out.push_str(&body[..at]);
    if at > 0 && !body[..at].ends_with('\n') {
        out.push(' ');
    }
    out.push_str(RUNTIME_PRELUDE);
    for (name, statement) in &analysis.rxjs {
        if body.contains(&format!("{name}.")) {
            out.push(' ');
            out.push_str(statement);
        }
    }
    if !body[at..].starts_with(['\n', '\r']) && at < body.len() {
        out.push(' ');
    }
    out.push_str(&body[at..]);
    out
}

/// Groups mutants of the same place and nests places by span. `placed` is sorted outer-first.
fn build_tree(placed: Vec<(&Mutation, u32)>) -> Vec<Site<'_>> {
    let mut roots: Vec<Site> = Vec::new();
    for (m, id) in placed {
        insert(&mut roots, m, id);
    }

    roots
}

fn insert<'m>(sites: &mut Vec<Site<'m>>, m: &'m Mutation, id: u32) {
    if let Some(last) = sites.last_mut() {
        if last.kind == m.kind && last.start == m.start && last.end == m.end {
            last.mutants.push((m, id));
            return;
        }

        if last.start <= m.start && m.end <= last.end {
            insert(&mut last.children, m, id);
            return;
        }
    }

    sites.push(Site { kind: m.kind, start: m.start, end: m.end, mutants: vec![(m, id)], children: Vec::new() });
}

/// The text of `source[start..end]` with the nested places instrumented and `edits` applied. An edit that covers
/// a nested place replaces it (the mutant drops that code, and the mutants in it with it). `wrapped` is true when
/// the range is a place's own text, which its wrapper already precedes.
fn render(source: &str, start: u32, end: u32, children: &[Site], edits: &[Edit], wrapped: bool) -> String {
    enum Item<'a, 'm> {
        Edit(&'a Edit),
        Child(&'a Site<'m>),
    }

    let mut items: Vec<(u32, u32, u8, Item)> = Vec::with_capacity(children.len() + edits.len());
    for edit in edits {
        items.push((edit.start, edit.end, 0, Item::Edit(edit)));
    }
    for child in children {
        items.push((child.start, child.end, 1, Item::Child(child)));
    }
    // An edit before a place that starts at the same offset, so a covering edit wins.
    items.sort_by_key(|(s, e, order, _)| (*s, *order, u32::MAX - *e));

    let mut out = String::new();
    let mut at = start;
    for (s, e, _, item) in items {
        if s < at {
            // Inside an edit already applied.
            continue;
        }

        out.push_str(&source[at as usize..s as usize]);
        match item {
            Item::Edit(edit) => out.push_str(&edit.text),
            // Only the outermost wrapper at the start of a statement needs the `;`.
            Item::Child(child) => out.push_str(&instrument(source, child, !(wrapped && s == start))),
        }
        at = e;
    }

    out.push_str(&source[at as usize..end as usize]);
    out
}

fn instrument(source: &str, site: &Site, statement_start: bool) -> String {
    let original = render(source, site.start, site.end, &site.children, &[], true);
    let is = |id: u32| format!("{RUNTIME_NAME}.is({id})");
    match site.kind {
        SiteKind::Statement => {
            let guard = site.mutants.iter().map(|(_, id)| is(*id)).collect::<Vec<_>>().join(" || ");
            // Braces keep a following `else` with the statement it belonged to.
            format!("{{if (!({guard})) {{{original}}}}}")
        }
        SiteKind::Expression => {
            let mut out = String::new();
            if statement_start && site.mutants.iter().any(|(m, _)| m.needs_semicolon) {
                // A statement starting with `(` would continue the previous line when it has no semicolon.
                out.push(';');
            }

            out.push('(');
            for (m, id) in &site.mutants {
                let mutant = render(source, site.start, site.end, &site.children, &m.edits, true);
                out.push_str(&format!("{} ? ({mutant}) : ", is(*id)));
            }

            out.push('(');
            out.push_str(&original);
            out.push_str("))");
            out
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::analyze::analyze;

    fn instrumented(source: &str, file: &str) -> String {
        instrumented_with(source, file, &|_| true)
    }

    /// Without the condition and body-removal mutants, for tests about how other mutants are placed.
    fn instrumented_plain(source: &str, file: &str) -> String {
        instrumented_with(source, file, &|id| !id.starts_with("cond.") && id != "block.removal")
    }

    fn instrumented_with(source: &str, file: &str, enabled: &dyn Fn(&str) -> bool) -> String {
        let analysis = analyze(source, file, enabled).expect("parses");
        place(&analysis, &|i| i as u32 + 1)
    }

    fn body(code: &str) -> &str {
        code.split_once(RUNTIME_PRELUDE).map_or(code, |(_, rest)| rest).trim_start()
    }

    #[test]
    fn wraps_an_expression_with_each_mutant_and_keeps_the_original_last() {
        let code = instrumented("const x = a + b;", "x.js");
        assert_eq!(body(&code), "const x = (__mutate$.is(1) ? (a - b) : (a + b));");
    }

    #[test]
    fn nested_mutants_are_instrumented_inside_every_branch() {
        let code = instrumented("f(a * b + c);", "x.js");
        // The statement (1) holds the sum (2), whose branches hold the product (3).
        let product = "(__mutate$.is(3) ? (a / b) : (a * b))";
        assert_eq!(body(&code), format!("{{if (!(__mutate$.is(1))) {{f((__mutate$.is(2) ? ({product} - c) : ({product} + c)));}}}}"));
    }

    #[test]
    fn a_wrapped_expression_at_the_start_of_a_statement_gets_a_semicolon() {
        // Without the `;`, `1\n(...)` would call 1.
        let code = instrumented("let a = 1\n'abc'.length\n", "x.js");
        assert!(code.ends_with("let a = 1\n;(__mutate$.is(1) ? (\"\") : ('abc')).length\n"), "{code}");
    }

    #[test]
    fn only_the_outermost_of_nested_wrappers_gets_the_semicolon() {
        let code = instrumented_plain("let a = 1\n!x || y\n", "x.js");
        assert_eq!(code.matches(";(").count(), 1, "{code}");
        assert!(
            code.ends_with(
                "let a = 1\n;(__mutate$.is(1) ? ((__mutate$.is(2) ? (x) : (!x)) && y) : ((__mutate$.is(2) ? (x) : (!x)) || y))\n"
            ),
            "{code}"
        );
    }

    #[test]
    fn the_prelude_goes_after_the_hashbang_and_directives_without_a_new_line() {
        let code = instrumented("#!/usr/bin/env node\n'use strict';\nconst a = !b;\n", "x.js");
        let lines: Vec<&str> = code.lines().collect();
        assert_eq!(lines.len(), 3);
        assert_eq!(lines[0], "#!/usr/bin/env node");
        assert!(lines[1].starts_with("'use strict'; var __mutate$"), "{}", lines[1]);
        assert_eq!(lines[2], "const a = (__mutate$.is(1) ? (b) : (!b));");
    }

    #[test]
    fn type_annotations_and_comments_stay_as_written() {
        let code = instrumented_plain("function f(a: number /* n */, b: number): number { return a - b; }", "x.ts");
        assert_eq!(body(&code), "function f(a: number /* n */, b: number): number { return (__mutate$.is(1) ? (a + b) : (a - b)); }");
    }

    #[test]
    fn suppressed_mutants_are_not_placed() {
        let code = instrumented("// mutate-disable-next-line\nconst a = x > 1;\n", "x.js");
        assert!(!code.contains("__mutate$.is("), "{code}");
    }

    #[test]
    fn removing_a_filter_drops_the_mutants_in_its_callback() {
        let code = instrumented("const a = xs.filter((x) => x > 1);", "x.js");
        // filter-removal (1) is `xs`; the original keeps the callback's mutants (2, 3).
        assert!(code.contains("__mutate$.is(1) ? (xs) : (xs.filter((x) => (__mutate$.is(2)"), "{code}");
    }

    #[test]
    fn a_removed_function_body_stays_a_block() {
        let code = instrumented_with("function f() { g(); h(); }", "x.js", &|id| id == "block.removal");
        assert_eq!(body(&code), "function f() {if (!(__mutate$.is(1))) {{ g(); h(); }}}");
    }

    #[test]
    fn each_optional_link_is_removed_on_its_own() {
        let code = instrumented_with("const v = x?.a?.[0];", "x.js", &|id| id == "optional.removal");
        assert_eq!(body(&code), "const v = (__mutate$.is(1) ? (x.a?.[0]) : __mutate$.is(2) ? (x?.a[0]) : (x?.a?.[0]));");
    }
}
