//! The classes of a PHP project: what a method overrides decides whether it can be less visible.

use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};

use tree_sitter::{Node, Parser};
use walkdir::WalkDir;

use crate::language::Language;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Visibility {
    Public,
    Protected,
    Private,
}

/// A class, interface, trait or enum.
#[derive(Clone, Debug, Default)]
pub struct Type {
    /// Its full name in lower case; empty for a class without a name.
    pub name: String,
    /// What it extends and implements.
    pub parents: Vec<String>,
    pub methods: HashMap<String, Visibility>,
}

/// The types of one file by where they start (byte offset).
pub type FileTypes = HashMap<usize, Type>;

#[derive(Default)]
pub struct Types {
    known: HashMap<String, Type>,
    /// Methods that are taken as a value: `$this->f(...)`.
    pub taken: HashSet<String>,
}

pub struct Ancestors {
    /// How visible the method is in what the class extends or implements.
    pub found: Option<Visibility>,
    /// The class has `__call`, or may have it: what it extends is unknown.
    pub calls_anything: bool,
}

/// What PHP's own types ask for. Those without a method a class can override are here to be known.
const BUILT_IN: &[(&str, &[&str])] = &[
    ("arrayaccess", &["offsetexists", "offsetget", "offsetset", "offsetunset"]),
    ("backedenum", &["from", "tryfrom", "cases"]),
    ("countable", &["count"]),
    ("iterator", &["current", "key", "next", "rewind", "valid"]),
    ("iteratoraggregate", &["getiterator"]),
    ("jsonserializable", &["jsonserialize"]),
    ("outeriterator", &["getinneriterator", "current", "key", "next", "rewind", "valid"]),
    ("recursiveiterator", &["getchildren", "haschildren", "current", "key", "next", "rewind", "valid"]),
    ("seekableiterator", &["seek", "current", "key", "next", "rewind", "valid"]),
    ("serializable", &["serialize", "unserialize"]),
    ("sessionhandlerinterface", &["close", "destroy", "gc", "open", "read", "write"]),
    ("splobserver", &["update"]),
    ("splsubject", &["attach", "detach", "notify"]),
    ("stringable", &[]),
    ("stdclass", &[]),
    ("throwable", &[]),
    ("traversable", &[]),
    ("unitenum", &["cases"]),
    // The methods of exceptions are final.
    ("argumentcounterror", &[]),
    ("arithmeticerror", &[]),
    ("badfunctioncallexception", &[]),
    ("badmethodcallexception", &[]),
    ("divisionbyzeroerror", &[]),
    ("domainexception", &[]),
    ("error", &[]),
    ("errorexception", &[]),
    ("exception", &[]),
    ("invalidargumentexception", &[]),
    ("jsonexception", &[]),
    ("lengthexception", &[]),
    ("logicexception", &[]),
    ("outofboundsexception", &[]),
    ("outofrangeexception", &[]),
    ("overflowexception", &[]),
    ("rangeexception", &[]),
    ("runtimeexception", &[]),
    ("typeerror", &[]),
    ("underflowexception", &[]),
    ("unexpectedvalueexception", &[]),
    ("valueerror", &[]),
];

struct Scan<'a> {
    source: &'a str,
    namespace: String,
    uses: HashMap<String, String>,
    types: FileTypes,
    taken: HashSet<String>,
}

/// Finds the types of a file, and the methods it takes as values.
pub fn scan(root: Node, source: &str) -> (FileTypes, HashSet<String>) {
    let mut scan = Scan { source, namespace: String::new(), uses: HashMap::new(), types: HashMap::new(), taken: HashSet::new() };
    scan.visit(root);
    (scan.types, scan.taken)
}

impl Scan<'_> {
    fn text(&self, node: Node) -> String {
        self.source[node.start_byte()..node.end_byte()].to_ascii_lowercase()
    }

    fn visit(&mut self, node: Node) {
        match node.kind() {
            "namespace_definition" => {
                self.namespace = node.child_by_field_name("name").map_or(String::new(), |n| self.text(n));
                self.uses.clear();
            }
            "namespace_use_declaration" => {
                self.imports(node);
                return;
            }
            "class_declaration" | "interface_declaration" | "trait_declaration" | "enum_declaration" | "anonymous_class" => {
                self.declared(node)
            }
            "member_call_expression" | "nullsafe_member_call_expression" | "scoped_call_expression" => {
                let is_value = node
                    .child_by_field_name("arguments")
                    .and_then(|a| a.named_child(0))
                    .is_some_and(|a| a.kind() == "variadic_placeholder");
                if is_value && let Some(name) = node.child_by_field_name("name") {
                    self.taken.insert(self.text(name));
                }
            }
            _ => {}
        }

        let mut cursor = node.walk();
        for child in node.named_children(&mut cursor) {
            self.visit(child);
        }
    }

    fn imports(&mut self, node: Node) {
        let mut cursor = node.walk();
        // The start that `use A\{B, C}` gives its names.
        let start = node.named_children(&mut cursor).find(|c| c.kind() == "namespace_name").map_or(String::new(), |n| self.text(n) + "\\");
        let mut left = vec![node];
        while let Some(next) = left.pop() {
            let mut cursor = next.walk();
            for child in next.named_children(&mut cursor) {
                if child.kind() == "namespace_use_clause" {
                    let alias = child.child_by_field_name("alias");
                    let Some(name) = child.named_child(0) else {
                        continue;
                    };
                    let full = start.clone() + self.text(name).trim_start_matches('\\');
                    let short = alias.map_or_else(|| full.rsplit('\\').next().unwrap_or(&full).to_string(), |a| self.text(a));
                    self.uses.insert(short, full);
                } else {
                    left.push(child);
                }
            }
        }
    }

    fn resolve(&self, name: &str) -> String {
        if let Some(full) = name.strip_prefix('\\') {
            return full.to_string();
        }

        let (first, rest) = name.split_once('\\').map_or((name, None), |(first, rest)| (first, Some(rest)));
        match (self.uses.get(first), rest) {
            (Some(full), None) => full.clone(),
            (Some(full), Some(rest)) => format!("{full}\\{rest}"),
            _ if self.namespace.is_empty() => name.to_string(),
            _ => format!("{}\\{name}", self.namespace),
        }
    }

    fn declared(&mut self, node: Node) {
        let name = node.child_by_field_name("name").map_or(String::new(), |n| self.text(n));
        let name = if name.is_empty() || self.namespace.is_empty() { name } else { format!("{}\\{name}", self.namespace) };
        let mut found = Type { name, ..Type::default() };
        let mut cursor = node.walk();
        for part in node.named_children(&mut cursor) {
            if matches!(part.kind(), "base_clause" | "class_interface_clause") {
                let mut names = part.walk();
                found.parents.extend(part.named_children(&mut names).map(|n| self.resolve(&self.text(n))));
            }
        }

        if node.kind() == "enum_declaration" {
            found.parents.push("backedenum".to_string());
        }

        if let Some(body) = node.child_by_field_name("body") {
            let mut members = body.walk();
            for method in body.named_children(&mut members).filter(|m| m.kind() == "method_declaration") {
                let mut words = method.walk();
                let visibility = method.named_children(&mut words).find(|c| c.kind() == "visibility_modifier").map_or(
                    Visibility::Public,
                    |v| match self.text(v).as_str() {
                        "protected" => Visibility::Protected,
                        "private" => Visibility::Private,
                        _ => Visibility::Public,
                    },
                );
                if let Some(name) = method.child_by_field_name("name") {
                    found.methods.insert(self.text(name), visibility);
                }
            }
        }

        self.types.insert(node.start_byte(), found);
    }
}

impl Types {
    /// Reads every PHP file of the project, and of its packages those that hold what its classes extend.
    pub fn read(root: &Path) -> Self {
        let mut types = Self::default();
        let mut parser = Parser::new();
        if parser.set_language(&Language::Php.grammar()).is_err() {
            return types;
        }

        for file in files(root, false) {
            types.add_file(&mut parser, &file, true);
        }

        let mut packages: Option<HashMap<String, Vec<PathBuf>>> = None;
        let mut left: Vec<String> = types.known.values().flat_map(|t| t.parents.clone()).collect();
        let mut seen = HashSet::new();
        while let Some(name) = left.pop() {
            if !seen.insert(name.clone()) || types.known.contains_key(&name) || is_built_in(&name) {
                continue;
            }

            // A class is in a file of its name.
            let packages = packages.get_or_insert_with(|| {
                let mut by_name: HashMap<String, Vec<PathBuf>> = HashMap::new();
                for file in files(&root.join("vendor"), true) {
                    if let Some(stem) = file.file_stem() {
                        by_name.entry(stem.to_string_lossy().to_ascii_lowercase()).or_default().push(file);
                    }
                }

                by_name
            });
            for file in packages.get(name.rsplit('\\').next().unwrap_or(&name)).cloned().unwrap_or_default() {
                left.extend(types.add_file(&mut parser, &file, false));
            }
        }

        types
    }

    fn add_file(&mut self, parser: &mut Parser, file: &Path, own: bool) -> Vec<String> {
        let Some((source, tree)) =
            std::fs::read_to_string(file).ok().and_then(|source| parser.parse(&source, None).map(|tree| (source, tree)))
        else {
            return Vec::new();
        };
        let (types, taken) = scan(tree.root_node(), &source);
        if own {
            self.taken.extend(taken);
        }

        self.add(types)
    }

    /// Adds the types of a file and returns what they extend.
    pub fn add(&mut self, types: FileTypes) -> Vec<String> {
        let named = types.into_values().filter(|t| !t.name.is_empty()).collect::<Vec<_>>();
        let parents = named.iter().flat_map(|t| t.parents.clone()).collect();
        self.known.extend(named.into_iter().map(|t| (t.name.clone(), t)));
        parents
    }

    /// What the class at `start` of a file inherits under the name `method`.
    pub fn ancestors(&self, file: &FileTypes, start: usize, method: &str) -> Ancestors {
        let Some(own) = file.get(&start) else {
            return Ancestors { found: None, calls_anything: true };
        };
        let calls = |t: &Type| t.methods.contains_key("__call") || t.methods.contains_key("__callstatic");
        let mut result = Ancestors { found: None, calls_anything: calls(own) };
        self.each_ancestor(file, own, &mut |name, ancestor| match ancestor {
            Some(t) => {
                result.calls_anything |= calls(t);
                match t.methods.get(method) {
                    Some(Visibility::Public) => result.found = Some(Visibility::Public),
                    Some(Visibility::Protected) if result.found.is_none() => result.found = Some(Visibility::Protected),
                    _ => {}
                }
            }
            None => match BUILT_IN.iter().find(|(n, _)| *n == name) {
                Some((_, methods)) if methods.contains(&method) => result.found = Some(Visibility::Public),
                Some(_) => {}
                None => result.calls_anything = true,
            },
        });
        result
    }

    fn each_ancestor<'t>(&'t self, file: &'t FileTypes, of: &'t Type, visit: &mut dyn FnMut(&str, Option<&'t Type>)) {
        let mut left: Vec<&String> = of.parents.iter().collect();
        let mut seen = HashSet::new();
        while let Some(name) = left.pop() {
            if seen.insert(name) {
                let found = file.values().find(|t| t.name == *name).or_else(|| self.known.get(name));
                visit(name, found);
                left.extend(found.map_or([].iter(), |t| t.parents.iter()));
            }
        }
    }

    /// True when a class that extends the one at `start` has its own `method`.
    pub fn is_overridden(&self, file: &FileTypes, start: usize, method: &str) -> bool {
        let Some(own) = file.get(&start).filter(|t| !t.name.is_empty()) else {
            return false;
        };
        file.values().chain(self.known.values()).filter(|t| t.methods.contains_key(method)).any(|t| {
            let mut extends = false;
            self.each_ancestor(file, t, &mut |name, _| extends |= name == own.name);
            extends
        })
    }
}

fn is_built_in(name: &str) -> bool {
    BUILT_IN.iter().any(|(n, _)| *n == name)
}

fn files(root: &Path, packages: bool) -> Vec<PathBuf> {
    WalkDir::new(root)
        .into_iter()
        .filter_entry(move |e| {
            let name = e.file_name().to_string_lossy();
            e.depth() == 0
                || !e.file_type().is_dir()
                || !(name.starts_with('.') || name == "node_modules" || (!packages && name == "vendor"))
        })
        .filter_map(Result::ok)
        .filter(|e| e.file_type().is_file() && e.path().extension().is_some_and(|x| x == "php"))
        .map(|e| e.into_path())
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn types(source: &str) -> (FileTypes, HashSet<String>) {
        let mut parser = Parser::new();
        parser.set_language(&Language::Php.grammar()).unwrap();
        let tree = parser.parse(source, None).unwrap();
        scan(tree.root_node(), source)
    }

    fn named<'t>(types: &'t FileTypes, name: &str) -> (usize, &'t Type) {
        types.iter().map(|(at, t)| (*at, t)).find(|(_, t)| t.name == name).unwrap()
    }

    #[test]
    fn names_are_resolved_with_the_namespace_and_the_imports() {
        let (found, _) = types(
            "<?php namespace App; use Lib\\{One, Two as Deux}; use Other\\Base; class A extends Base implements One, Deux, \\Countable, Near, Deux\\In {}",
        );
        let (_, a) = named(&found, "app\\a");
        assert_eq!(a.parents, ["other\\base", "lib\\one", "lib\\two", "countable", "app\\near", "lib\\two\\in"]);
    }

    #[test]
    fn a_method_is_found_in_all_that_a_class_extends() {
        let (found, taken) = types(
            "<?php interface I { function f(); } abstract class B implements I { protected function g() {} } \
             class C extends B implements Countable { function f() { return $this->h(...); } function g() {} function h() {} function count() {} }",
        );
        let all = Types::default();
        let at = named(&found, "c").0;
        let seen = |method: &str| all.ancestors(&found, at, method).found;
        assert_eq!(seen("f"), Some(Visibility::Public));
        assert_eq!(seen("g"), Some(Visibility::Protected));
        assert_eq!(seen("h"), None);
        assert_eq!(seen("count"), Some(Visibility::Public));
        assert!(!all.ancestors(&found, at, "h").calls_anything);
        assert!(all.is_overridden(&found, named(&found, "b").0, "g"));
        assert!(!all.is_overridden(&found, at, "g"));
        assert!(taken.contains("h"));
    }

    #[test]
    fn a_class_that_answers_any_call_or_extends_the_unknown_is_told_apart() {
        let (found, _) = types("<?php class A { function __call($n, $a) {} } class B extends A {} class C extends Missing {} class D {}");
        let all = Types::default();
        let any = |name: &str| all.ancestors(&found, named(&found, name).0, "f").calls_anything;
        assert!(any("a"));
        assert!(any("b"));
        assert!(any("c"));
        assert!(!any("d"));
    }
}
