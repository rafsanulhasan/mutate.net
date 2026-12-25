//! Mutators for RxJS: operators that combine, select or time values differently, operators that are left out, and
//! errors nobody looks after. The ids name what an operator does, so they are the same for the reactive libraries of
//! the other languages. js/src/rxjs.mjs holds the same tables and rules.

use std::collections::{HashMap, HashSet};

use oxc_ast::ast::*;

/// Operators and what takes their place: id, description, (from, to).
#[allow(clippy::type_complexity)]
pub const SWAPS: &[(&str, &str, &[(&str, &str)])] = &[
    ("rx.combine-latest-to-zip", "combineLatest([a, b]) to zip([a, b])", &[("combineLatest", "zip"), ("combineLatestWith", "zipWith")]),
    ("rx.zip-to-combine-latest", "zip([a, b]) to combineLatest([a, b])", &[("zip", "combineLatest"), ("zipWith", "combineLatestWith")]),
    ("rx.merge-to-concat", "merge(a, b) to concat(a, b), mergeMap(f) to concatMap(f)", &[("merge", "concat"), ("mergeWith", "concatWith"), ("mergeMap", "concatMap"), ("mergeAll", "concatAll")]),
    ("rx.concat-to-merge", "concat(a, b) to merge(a, b), concatMap(f) to mergeMap(f)", &[("concat", "merge"), ("concatWith", "mergeWith"), ("concatMap", "mergeMap"), ("concatAll", "mergeAll")]),
    ("rx.switch-to-merge", "switchMap(f) to mergeMap(f): keep the older inner streams too", &[("switchMap", "mergeMap"), ("switchAll", "mergeAll")]),
    ("rx.merge-to-switch", "mergeMap(f) to switchMap(f): drop the older inner streams", &[("mergeMap", "switchMap"), ("mergeAll", "switchAll")]),
    ("rx.exhaust-to-merge", "exhaustMap(f) to mergeMap(f): do not skip values while an inner stream runs", &[("exhaustMap", "mergeMap"), ("exhaustAll", "mergeAll")]),
    ("rx.race-to-merge", "race(a, b) to merge(a, b)", &[("race", "merge"), ("raceWith", "mergeWith")]),
    ("rx.take-to-skip", "take(n) to skip(n)", &[("take", "skip")]),
    ("rx.skip-to-take", "skip(n) to take(n)", &[("skip", "take")]),
    ("rx.take-while-to-skip-while", "takeWhile(p) to skipWhile(p)", &[("takeWhile", "skipWhile")]),
    ("rx.skip-while-to-take-while", "skipWhile(p) to takeWhile(p)", &[("skipWhile", "takeWhile")]),
    ("rx.take-until-to-skip-until", "takeUntil(other) to skipUntil(other)", &[("takeUntil", "skipUntil")]),
    ("rx.skip-until-to-take-until", "skipUntil(other) to takeUntil(other)", &[("skipUntil", "takeUntil")]),
    ("rx.take-last-to-skip-last", "takeLast(n) to skipLast(n)", &[("takeLast", "skipLast")]),
    ("rx.skip-last-to-take-last", "skipLast(n) to takeLast(n)", &[("skipLast", "takeLast")]),
    ("rx.debounce-to-throttle", "debounceTime(t) to throttleTime(t): send while values keep coming", &[("debounceTime", "throttleTime"), ("debounce", "throttle")]),
    ("rx.throttle-to-debounce", "throttleTime(t) and auditTime(t) to debounceTime(t): send only after a pause", &[("throttleTime", "debounceTime"), ("throttle", "debounce"), ("auditTime", "debounceTime"), ("audit", "debounce")]),
    ("rx.first-to-last", "first() to last()", &[("first", "last")]),
    ("rx.last-to-first", "last() to first()", &[("last", "first")]),
    ("rx.min-to-max", "min() to max()", &[("min", "max")]),
    ("rx.max-to-min", "max() to min()", &[("max", "min")]),
    ("rx.scan-to-reduce", "scan(f) to reduce(f): only the last result", &[("scan", "reduce")]),
    ("rx.reduce-to-scan", "reduce(f) to scan(f): every result on the way", &[("reduce", "scan")]),
    ("rx.replay-to-publish", "shareReplay() to share(): late subscribers miss the earlier values", &[("shareReplay", "share")]),
];

/// Operators that keep the type of the stream, so the stream can do without them.
pub const REMOVALS: &[(&str, &str, &[&str])] = &[
    ("rx.remove-filter", "remove filter(p)", &["filter"]),
    ("rx.remove-distinct", "remove distinct() and distinctUntilChanged()", &["distinct", "distinctUntilChanged", "distinctUntilKeyChanged"]),
    ("rx.remove-debounce", "remove debounceTime(t)", &["debounceTime", "debounce"]),
    ("rx.remove-throttle", "remove throttleTime(t), auditTime(t) and sampleTime(t)", &["throttleTime", "throttle", "auditTime", "audit", "sampleTime", "sample"]),
    ("rx.remove-delay", "remove delay(t)", &["delay", "delayWhen"]),
    ("rx.remove-start-with", "remove startWith(x)", &["startWith"]),
    ("rx.remove-append", "remove endWith(x)", &["endWith"]),
    ("rx.remove-default-if-empty", "remove defaultIfEmpty(x)", &["defaultIfEmpty"]),
    ("rx.remove-catch", "remove catchError(f)", &["catchError", "onErrorResumeNextWith"]),
    ("rx.remove-retry", "remove retry(n)", &["retry", "retryWhen"]),
    ("rx.remove-repeat", "remove repeat(n)", &["repeat", "repeatWhen"]),
    ("rx.remove-timeout", "remove timeout(t)", &["timeout"]),
    ("rx.remove-tap", "remove tap(f)", &["tap"]),
    ("rx.remove-finally", "remove finalize(f)", &["finalize"]),
    ("rx.remove-take", "remove take(n)", &["take"]),
    ("rx.remove-take-until", "remove takeUntil(other) and takeUntilDestroyed()", &["takeUntil", "takeUntilDestroyed"]),
    ("rx.remove-share", "remove share() and shareReplay(): every subscriber starts the source again", &["share", "shareReplay"]),
];

const HANDLERS: &[(&str, &str)] = &[
    ("rx.drop-error-handler", "subscribe({ next, error }) to subscribe({ next })"),
    ("rx.drop-completed-handler", "subscribe({ next, complete }) to subscribe({ next })"),
    ("rx.error-to-completed", "subject.error(e) to subject.complete()"),
];

pub fn catalog() -> impl Iterator<Item = (&'static str, &'static str)> {
    let swaps = SWAPS.iter().map(|(id, description, _)| (*id, *description));
    swaps.chain(REMOVALS.iter().map(|(id, description, _)| (*id, *description))).chain(HANDLERS.iter().copied())
}

/// The modules operators come from, and the name a mutated file gets the whole module under.
const MODULES: &[(&str, Option<&str>)] =
    &[("rxjs", Some("__mutateRx$")), ("rxjs/operators", Some("__mutateRxOperators$")), ("@angular/core/rxjs-interop", None)];

fn module(source: &str) -> Option<&'static (&'static str, Option<&'static str>)> {
    MODULES.iter().find(|(name, _)| *name == source)
}

/// What a file calls RxJS by: the local names of the operators it imports or requires (with the operator and the name
/// of its module in a mutated file), and the names of whole modules.
#[derive(Default)]
pub struct Names {
    pub operators: HashMap<String, (String, Option<&'static str>)>,
    pub namespaces: HashSet<String>,
    /// The modules, and whether the file imports or requires them.
    modules: Vec<(&'static str, bool)>,
}

impl Names {
    pub fn of(program: &Program) -> Self {
        let mut names = Self::default();
        for statement in &program.body {
            match statement {
                Statement::ImportDeclaration(import) if !import.import_kind.is_type() => {
                    let Some((source, alias)) = module(import.source.value.as_str().unwrap_or_default()) else { continue };
                    for specifier in import.specifiers.iter().flatten() {
                        match specifier {
                            ImportDeclarationSpecifier::ImportSpecifier(s) if !s.import_kind.is_type() => {
                                names.add(source, true, s.local.name.as_str(), Some((s.imported.name().to_string(), *alias)));
                            }
                            ImportDeclarationSpecifier::ImportNamespaceSpecifier(s) => names.add(source, true, s.local.name.as_str(), None),
                            _ => {}
                        }
                    }
                }
                Statement::VariableDeclaration(declaration) => {
                    for declarator in &declaration.declarations {
                        let Some(Expression::CallExpression(call)) = &declarator.init else { continue };
                        let ([Argument::StringLiteral(path)], Expression::Identifier(callee)) = (call.arguments.as_slice(), &call.callee) else {
                            continue;
                        };
                        let Some((source, alias)) = module(path.value.as_str().unwrap_or_default()) else { continue };
                        if callee.name != "require" {
                            continue;
                        }

                        match &declarator.id {
                            BindingPattern::BindingIdentifier(id) => names.add(source, false, id.name.as_str(), None),
                            BindingPattern::ObjectPattern(pattern) => {
                                for property in &pattern.properties {
                                    if let (PropertyKey::StaticIdentifier(key), BindingPattern::BindingIdentifier(value)) = (&property.key, &property.value) {
                                        names.add(source, false, value.name.as_str(), Some((key.name.to_string(), *alias)));
                                    }
                                }
                            }
                            _ => {}
                        }
                    }
                }
                _ => {}
            }
        }

        names
    }

    fn add(&mut self, source: &'static str, import: bool, local: &str, operator: Option<(String, Option<&'static str>)>) {
        match operator {
            Some(operator) => drop(self.operators.insert(local.to_string(), operator)),
            None => drop(self.namespaces.insert(local.to_string())),
        }
        if !self.modules.iter().any(|(name, _)| *name == source) {
            self.modules.push((source, import));
        }
    }

    /// True when the file uses RxJS.
    pub fn any(&self) -> bool {
        !self.modules.is_empty()
    }

    /// True for a call on the whole module (`Rx.filter(...)`), which is no array method.
    pub fn is_namespace(&self, expression: &Expression) -> bool {
        matches!(expression, Expression::Identifier(id) if self.namespaces.contains(id.name.as_str()))
    }

    /// Per module, the name mutants use and the statement that gives it to them.
    pub fn preludes(&self) -> Vec<(&'static str, String)> {
        self.modules
            .iter()
            .filter_map(|(source, import)| {
                let name = module(source)?.1?;
                let text = if *import { format!("import * as {name} from '{source}';") } else { format!("var {name} = require('{source}');") };
                Some((name, text))
            })
            .collect()
    }
}

pub fn removal(name: &str) -> Option<&'static str> {
    REMOVALS.iter().find(|(_, _, names)| names.contains(&name)).map(|(id, _, _)| *id)
}

/// The ids and other operators of a call of `name`, without those the arguments do not fit: combineLatest of an
/// object, or takeWhile that keeps the last value.
pub fn swaps(name: &str, arguments: &[Argument]) -> Vec<(&'static str, &'static str)> {
    let fits = match name {
        "combineLatest" => !matches!(arguments.first(), Some(Argument::ObjectExpression(_))),
        "takeWhile" => arguments.len() < 2,
        _ => true,
    };
    if !fits {
        return Vec::new();
    }

    SWAPS.iter().flat_map(|(id, _, names)| names.iter().filter(|(from, _)| *from == name).map(|(_, to)| (*id, *to))).collect()
}

/// subscriber, observer, somethingSubject and something$: console.error(e) and log.error(e) are something else.
pub fn is_observer_name(expression: &Expression) -> bool {
    let name = match expression {
        Expression::Identifier(id) => id.name.as_str(),
        Expression::StaticMemberExpression(m) => m.property.name.as_str(),
        Expression::PrivateFieldExpression(m) => m.field.name.as_str(),
        _ => return false,
    }
    .to_ascii_lowercase();
    name == "subscriber" || name == "observer" || name.ends_with("subject") || name.ends_with('$')
}
