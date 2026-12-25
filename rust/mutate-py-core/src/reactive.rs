//! Mutators for RxPY (`reactivex`, and `rx` before version 4): operators that combine, select or time values
//! differently, and operators that are left out. The ids name what an operator does, so they are the same for the
//! reactive libraries of the other languages.

use std::collections::{HashMap, HashSet};

use tree_sitter::Node;

/// Operators and what takes their place: id, description, (from, to).
#[allow(clippy::type_complexity)]
pub const SWAPS: &[(&str, &str, &[(&str, &str)])] = &[
    (
        "rx.combine-latest-to-zip",
        "combine_latest(a, b) to zip(a, b)",
        &[("combine_latest", "zip")],
    ),
    (
        "rx.zip-to-combine-latest",
        "zip(a, b) to combine_latest(a, b)",
        &[("zip", "combine_latest")],
    ),
    (
        "rx.with-latest-from-to-combine-latest",
        "with_latest_from(b) to combine_latest(b)",
        &[("with_latest_from", "combine_latest")],
    ),
    (
        "rx.merge-to-concat",
        "merge(a, b) to concat(a, b), flat_map(f) to concat_map(f)",
        &[("merge", "concat"), ("flat_map", "concat_map")],
    ),
    (
        "rx.concat-to-merge",
        "concat(a, b) to merge(a, b), concat_map(f) to flat_map(f)",
        &[("concat", "merge"), ("concat_map", "flat_map")],
    ),
    (
        "rx.switch-to-merge",
        "flat_map_latest(f) to flat_map(f): keep the older inner streams too",
        &[
            ("flat_map_latest", "flat_map"),
            ("switch_map", "flat_map"),
            ("switch_latest", "merge_all"),
        ],
    ),
    (
        "rx.merge-to-switch",
        "flat_map(f) to flat_map_latest(f): drop the older inner streams",
        &[
            ("flat_map", "flat_map_latest"),
            ("merge_all", "switch_latest"),
        ],
    ),
    (
        "rx.race-to-merge",
        "amb(a, b) to merge(a, b)",
        &[("amb", "merge")],
    ),
    (
        "rx.take-to-skip",
        "take(n) to skip(n)",
        &[("take", "skip"), ("take_with_time", "skip_with_time")],
    ),
    (
        "rx.skip-to-take",
        "skip(n) to take(n)",
        &[("skip", "take"), ("skip_with_time", "take_with_time")],
    ),
    (
        "rx.take-while-to-skip-while",
        "take_while(p) to skip_while(p)",
        &[("take_while", "skip_while")],
    ),
    (
        "rx.skip-while-to-take-while",
        "skip_while(p) to take_while(p)",
        &[("skip_while", "take_while")],
    ),
    (
        "rx.take-until-to-skip-until",
        "take_until(other) to skip_until(other)",
        &[("take_until", "skip_until")],
    ),
    (
        "rx.skip-until-to-take-until",
        "skip_until(other) to take_until(other)",
        &[("skip_until", "take_until")],
    ),
    (
        "rx.take-last-to-skip-last",
        "take_last(n) to skip_last(n)",
        &[("take_last", "skip_last")],
    ),
    (
        "rx.skip-last-to-take-last",
        "skip_last(n) to take_last(n)",
        &[("skip_last", "take_last")],
    ),
    (
        "rx.debounce-to-throttle",
        "debounce(t) to throttle_first(t): send while values keep coming",
        &[
            ("debounce", "throttle_first"),
            ("throttle_with_timeout", "throttle_first"),
        ],
    ),
    (
        "rx.throttle-to-debounce",
        "throttle_first(t) and sample(t) to debounce(t): send only after a pause",
        &[("throttle_first", "debounce"), ("sample", "debounce")],
    ),
    (
        "rx.first-to-last",
        "first() to last()",
        &[("first", "last"), ("first_or_default", "last_or_default")],
    ),
    (
        "rx.last-to-first",
        "last() to first()",
        &[("last", "first"), ("last_or_default", "first_or_default")],
    ),
    ("rx.any-to-all", "some(p) to all(p)", &[("some", "all")]),
    ("rx.all-to-any", "all(p) to some(p)", &[("all", "some")]),
    (
        "rx.min-to-max",
        "min() to max()",
        &[("min", "max"), ("min_by", "max_by")],
    ),
    (
        "rx.max-to-min",
        "max() to min()",
        &[("max", "min"), ("max_by", "min_by")],
    ),
    (
        "rx.scan-to-reduce",
        "scan(f) to reduce(f): only the last result",
        &[("scan", "reduce")],
    ),
    (
        "rx.reduce-to-scan",
        "reduce(f) to scan(f): every result on the way",
        &[("reduce", "scan")],
    ),
    (
        "rx.replay-to-publish",
        "replay() to publish(): late subscribers miss the earlier values",
        &[("replay", "publish")],
    ),
];

/// Operators that keep the type of the stream, so the stream can do without them.
pub const REMOVALS: &[(&str, &str, &[&str])] = &[
    (
        "rx.remove-filter",
        "remove filter(p)",
        &["filter", "filter_indexed"],
    ),
    (
        "rx.remove-distinct",
        "remove distinct() and distinct_until_changed()",
        &["distinct", "distinct_until_changed"],
    ),
    (
        "rx.remove-debounce",
        "remove debounce(t)",
        &["debounce", "throttle_with_timeout", "throttle_with_mapper"],
    ),
    (
        "rx.remove-throttle",
        "remove throttle_first(t) and sample(t)",
        &["throttle_first", "sample"],
    ),
    (
        "rx.remove-delay",
        "remove delay(t)",
        &["delay", "delay_subscription", "delay_with_mapper"],
    ),
    (
        "rx.remove-start-with",
        "remove start_with(x)",
        &["start_with"],
    ),
    (
        "rx.remove-default-if-empty",
        "remove default_if_empty(x)",
        &["default_if_empty"],
    ),
    (
        "rx.remove-catch",
        "remove catch(f)",
        &["catch", "on_error_resume_next"],
    ),
    ("rx.remove-retry", "remove retry(n)", &["retry"]),
    ("rx.remove-repeat", "remove repeat(n)", &["repeat"]),
    (
        "rx.remove-timeout",
        "remove timeout(t)",
        &["timeout", "timeout_with_mapper"],
    ),
    (
        "rx.remove-tap",
        "remove do_action(f)",
        &["do", "do_action", "tap"],
    ),
    (
        "rx.remove-finally",
        "remove finally_action(f)",
        &["finally_action"],
    ),
    (
        "rx.remove-take",
        "remove take(n)",
        &["take", "take_with_time"],
    ),
    (
        "rx.remove-take-until",
        "remove take_until(other)",
        &["take_until", "take_until_with_time"],
    ),
    (
        "rx.remove-share",
        "remove share(): every subscriber starts the source again",
        &["share"],
    ),
];

pub const ERROR_TO_COMPLETED: &str = "rx.error-to-completed";

pub fn catalog() -> impl Iterator<Item = (&'static str, String)> {
    let swaps = SWAPS
        .iter()
        .map(|(id, description, _)| (*id, description.to_string()));
    let removals = REMOVALS
        .iter()
        .map(|(id, description, _)| (*id, description.to_string()));
    let error = (
        ERROR_TO_COMPLETED,
        "observer.on_error(e) to observer.on_completed()".to_string(),
    );
    swaps.chain(removals).chain([error])
}

/// What a file calls RxPY by.
#[derive(Default)]
pub struct Names {
    /// `rx` of `import reactivex as rx`, whose functions make streams.
    roots: HashSet<String>,
    /// `ops` of `from reactivex import operators as ops`.
    operators: HashSet<String>,
    /// `where` of `from reactivex.operators import filter as where`: the module and the name in it.
    functions: HashMap<String, (String, String)>,
}

/// An operator that a call names.
pub struct Operator {
    pub name: String,
    /// False for a function that makes a stream from others (`rx.merge(a, b)`): nothing is left without it.
    pub removable: bool,
    /// The module to take another operator from, when the file imports this one by name.
    pub module: Option<String>,
}

impl Names {
    pub fn of(root: Node, source: &str) -> Self {
        let mut names = Self::default();
        names.read(root, source);
        names
    }

    fn read(&mut self, node: Node, source: &str) {
        let text = |n: Node| source[n.start_byte()..n.end_byte()].to_string();
        let mut cursor = node.walk();
        if !matches!(node.kind(), "import_statement" | "import_from_statement") {
            // Imports can also stand in a function or in `if TYPE_CHECKING:`; expressions hold none.
            if !node.kind().contains("expression") {
                node.named_children(&mut cursor)
                    .for_each(|child| self.read(child, source));
            }

            return;
        }

        let from = node.child_by_field_name("module_name").map(text);
        for item in node.children_by_field_name("name", &mut cursor) {
            let (name, alias) = match item.child_by_field_name("alias") {
                Some(alias) => (
                    item.child_by_field_name("name")
                        .map(text)
                        .unwrap_or_default(),
                    Some(text(alias)),
                ),
                None => (text(item), None),
            };
            let root = name.split('.').next().unwrap_or_default().to_string();
            match (from.as_deref(), name.as_str(), alias) {
                (None, "reactivex" | "rx", alias) => self.roots.extend([alias.unwrap_or(name)]),
                (None, "reactivex.operators" | "rx.operators", Some(alias)) => {
                    self.operators.extend([alias])
                }
                (None, "reactivex.operators" | "rx.operators", None) => self.roots.extend([root]),
                (Some("reactivex" | "rx"), "operators", alias) => {
                    self.operators.extend([alias.unwrap_or(name)])
                }
                (
                    Some(module @ ("reactivex" | "rx" | "reactivex.operators" | "rx.operators")),
                    _,
                    alias,
                ) => {
                    let local = alias.unwrap_or_else(|| name.clone());
                    self.functions.extend([(local, (module.to_string(), name))]);
                }
                _ => {}
            }
        }
    }

    pub fn any(&self) -> bool {
        !(self.roots.is_empty() && self.operators.is_empty() && self.functions.is_empty())
    }

    /// The operator that `object.name`, or `name` alone, stands for.
    pub fn operator(&self, object: Option<&str>, name: &str) -> Option<Operator> {
        let Some(object) = object else {
            let (module, name) = self.functions.get(name)?;
            return Some(Operator {
                name: name.clone(),
                removable: module.ends_with("operators"),
                module: Some(module.clone()),
            });
        };
        let removable = self.operators.contains(object)
            || object
                .strip_suffix(".operators")
                .is_some_and(|root| self.roots.contains(root));
        (removable || self.roots.contains(object)).then(|| Operator {
            name: name.to_string(),
            removable,
            module: None,
        })
    }
}

pub fn swaps(name: &str) -> impl Iterator<Item = (&'static str, &'static str)> {
    SWAPS.iter().flat_map(move |(id, _, names)| {
        names
            .iter()
            .filter(move |(from, _)| *from == name)
            .map(move |(_, to)| (*id, *to))
    })
}

pub fn removal(name: &str) -> Option<&'static str> {
    REMOVALS
        .iter()
        .find(|(_, _, names)| names.contains(&name))
        .map(|(id, _, _)| *id)
}
