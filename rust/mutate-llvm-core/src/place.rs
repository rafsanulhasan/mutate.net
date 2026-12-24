//! Puts every mutant into a module, each behind a call that asks whether it is the one to run. This happens before any
//! optimization, so the instructions are still those the source asks for, and a build with optimization works as well.
//! An instruction becomes a mutant when its debug location is in a source file of the project and the source has, at
//! that place, an operator the instruction can have been compiled from.

use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet};
use std::fmt::Write;

use mutate_debug_core::files::{Files, Sources};
use mutate_debug_core::source::{self, Kind, Source, Token};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};

use crate::ir::{self, Binary, Call, Instruction, Metadata, Operation};

/// A mutant in one module.
#[derive(Serialize, Deserialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct Site {
    pub path: String,
    pub mutator: String,
    pub start: usize,
    pub end: usize,
    pub original: String,
    pub replacement: String,
    pub description: String,
    /// What the program compares with the mutant that is on. The same mutant has the same one in every module.
    pub switch: u64,
    /// The removed function. It has to be one of the project's, which only the other modules may know.
    pub function: Option<String>,
}

#[derive(Default)]
pub struct Placed {
    pub text: String,
    /// The sources of the mutants, with a hash of their text.
    pub files: BTreeMap<String, String>,
    pub sites: Vec<Site>,
    /// The functions of the project that return nothing and are defined here.
    pub functions: BTreeSet<String>,
}

/// Instructions that can be compiled from the same operators.
#[derive(Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Debug)]
enum Class {
    Additive,
    Multiply,
    Divide,
    Remainder,
    BitAnd,
    BitOr,
    BitXor,
    ShiftLeft,
    ShiftRight,
    Relational,
    Equality,
    Negate,
    Not,
}

impl Class {
    fn of(operation: &Operation) -> Option<Self> {
        let binary = match operation {
            Operation::Binary(binary) | Operation::Overflowing(binary, _) => binary,
            Operation::FloatNegate(..) => return Some(Class::Negate),
            _ => return None,
        };
        Some(match binary.operator {
            "sub" if binary.left == "0" => Class::Negate,
            "add" | "sub" | "fadd" | "fsub" => Class::Additive,
            "mul" | "fmul" => Class::Multiply,
            "sdiv" | "udiv" | "fdiv" => Class::Divide,
            "srem" | "urem" | "frem" => Class::Remainder,
            "and" => Class::BitAnd,
            "or" => Class::BitOr,
            "xor" if matches!(binary.right, "true" | "-1") => Class::Not,
            "xor" => Class::BitXor,
            "shl" => Class::ShiftLeft,
            "lshr" | "ashr" => Class::ShiftRight,
            _ if matches!(predicate(binary), "eq" | "ne" | "oeq" | "one" | "ueq" | "une") => Class::Equality,
            "icmp" | "fcmp" => {
                comparison(predicate(binary))?;
                Class::Relational
            }
            _ => return None,
        })
    }

    fn token(self) -> Kind {
        match self {
            Class::Additive => Kind::Additive,
            Class::Multiply => Kind::Multiply,
            Class::Divide => Kind::Divide,
            Class::Remainder => Kind::Remainder,
            Class::BitAnd => Kind::BitAnd,
            Class::BitOr => Kind::BitOr,
            Class::BitXor => Kind::BitXor,
            Class::ShiftLeft => Kind::ShiftLeft,
            Class::ShiftRight => Kind::ShiftRight,
            Class::Relational => Kind::Relational,
            Class::Equality => Kind::Equality,
            Class::Negate => Kind::Negate,
            Class::Not => Kind::Not,
        }
    }
}

const OPERATORS: &[Kind] = &[
    Kind::Additive,
    Kind::Multiply,
    Kind::Divide,
    Kind::Remainder,
    Kind::BitAnd,
    Kind::BitOr,
    Kind::BitXor,
    Kind::ShiftLeft,
    Kind::ShiftRight,
    Kind::Relational,
    Kind::Equality,
    Kind::Not,
];

fn predicate<'a>(binary: &Binary<'a>) -> &'a str {
    binary.flags.rsplit(' ').next().unwrap_or("")
}

/// A predicate with its boundary moved, and the one of the opposite operator.
fn comparison(predicate: &str) -> Option<(&'static str, &'static str)> {
    Some(match predicate {
        "slt" => ("sle", "sge"),
        "sle" => ("slt", "sgt"),
        "sgt" => ("sge", "sle"),
        "sge" => ("sgt", "slt"),
        "ult" => ("ule", "uge"),
        "ule" => ("ult", "ugt"),
        "ugt" => ("uge", "ule"),
        "uge" => ("ugt", "ult"),
        // Both are false for a NaN, as the operators of the source are.
        "olt" => ("ole", "oge"),
        "ole" => ("olt", "ogt"),
        "ogt" => ("oge", "ole"),
        "oge" => ("ogt", "olt"),
        _ => return None,
    })
}

/// What a mutant does to its instruction.
enum Change {
    /// Instructions that compute another result; `{r}` is the result's name, `{c}` the switch and `{n}` a number.
    Result(String),
    /// Another constant for operand `.0`.
    Operand(usize, String),
    /// Nothing is called.
    Remove,
}

struct Function<'a> {
    /// The instructions that can be changed, by line.
    instructions: Vec<(usize, Instruction<'a>, (String, u32, u32))>,
}

pub fn place(text: &str, files: &Files) -> Placed {
    // An invoke is written on two lines.
    let text = &text.replace("\n          to label ", " to label ");
    let metadata = Metadata::read(text);
    let mut sources = Sources::default();
    let mut places: HashMap<&str, Option<(String, u32, u32)>> = HashMap::new();
    let mut placed = Placed::default();
    let mut changes: BTreeMap<usize, (Instruction, Vec<(u64, Change)>)> = BTreeMap::new();
    let mut function: Option<Function> = None;
    for (number, line) in text.lines().enumerate() {
        if line.starts_with("define ") {
            function = Some(Function { instructions: Vec::new() });
            placed.functions.extend(void_function(line, &metadata, files));
        } else if line == "}" {
            if let Some(function) = function.take() {
                function.changes(&sources, &mut placed.sites, &mut changes);
            }
        } else if let Some(function) = &mut function
            && let Some(instruction) = Instruction::read(line)
        {
            let place = places.entry(instruction.location).or_insert_with(|| {
                let place = metadata.place(instruction.location)?;
                let path = files.relative(&place.file)?;
                sources.load(files, &[Some(path.clone())]);
                sources.get(&path)?;
                Some((path, place.line, place.column))
            });
            if let Some(place) = place {
                function.instructions.push((number, instruction, place.clone()));
            }
        }
    }

    placed.files = placed.sites.iter().map(|s| (s.path.clone(), crate::units::hash(&sources[&s.path].text))).collect();
    placed.text = write(text, &changes);
    placed
}

/// The name of a function that returns nothing and is one of the project's, from its first line.
fn void_function(line: &str, metadata: &Metadata, files: &Files) -> Option<String> {
    let name = &line[line.find('@')?..];
    let name = if name.starts_with("@\"") { &name[..name[2..].find('"')? + 3] } else { &name[..name.find('(')?] };
    let subprogram = line.rsplit("!dbg ").next()?.split([' ', ',']).next()?;
    (metadata.returns_nothing(subprogram) && files.relative(&metadata.file(subprogram)?).is_some()).then(|| name.to_string())
}

impl<'a> Function<'a> {
    fn changes(self, sources: &Sources, sites: &mut Vec<Site>, changes: &mut BTreeMap<usize, (Instruction<'a>, Vec<(u64, Change)>)>) {
        // The instructions from one place and one kind of operator, in the order they run.
        let mut groups: BTreeMap<(&(String, u32, u32), Class), Vec<usize>> = BTreeMap::new();
        let mut panics = HashSet::new();
        for (i, (_, instruction, place)) in self.instructions.iter().enumerate() {
            if let Operation::Call(call) = &instruction.operation
                && call.name.contains("panic")
            {
                panics.insert(place);
            }

            if let Some(class) = Class::of(&instruction.operation) {
                groups.entry((place, class)).or_default().push(i);
            }
        }

        // The operator of each instruction. Bounds, overflow and zero checks compare before the code's own comparison.
        let mut operators: HashMap<usize, (Class, Token)> = HashMap::new();
        let mut checks: HashSet<usize> = HashSet::new();
        for ((place, class), members) in groups {
            let source = &sources[&place.0];
            let tokens: Vec<Token> = source.expression(place.1, place.2).into_iter().filter(|t| t.kind == class.token()).collect();
            let skipped = match class {
                Class::Relational | Class::Equality if panics.contains(place) => members.len().saturating_sub(tokens.len()),
                _ => 0,
            };
            checks.extend(&members[..skipped]);
            if !tokens.is_empty() {
                operators.extend(members[skipped..].iter().enumerate().map(|(n, i)| (*i, (class, tokens[n % tokens.len()]))));
            }
        }

        for (i, (line, instruction, place)) in self.instructions.into_iter().enumerate() {
            let source = &sources[&place.0];
            let line_start = source.expression(place.1, 0);
            if line_start.first().is_some_and(|t| source.is_test(t.start)) || checks.contains(&i) {
                continue;
            }

            let mut found = Vec::new();
            let mut add = |mutator: &str, token: (usize, usize), replacement: String, description: String, function, change| {
                let digest = Sha256::digest(format!("{}\0{}\0{mutator}", place.0, token.0));
                let switch = u64::from_le_bytes(digest[..8].try_into().unwrap()) >> 1 | 1;
                sites.push(Site {
                    path: place.0.clone(),
                    mutator: mutator.to_string(),
                    start: token.0,
                    end: token.1,
                    original: source.text[token.0..token.1].to_string(),
                    replacement,
                    description,
                    switch,
                    function,
                });
                found.push((switch, change));
            };
            if let Some((class, token)) = operators.get(&i) {
                for (mutator, replacement, name, code) in results(&instruction.operation, *class, source.text_of(token)) {
                    let description = format!("{} to {name}", operator_name(&instruction.operation));
                    add(mutator, (token.start, token.end), replacement, description, None, Change::Result(code));
                }
            }

            let expression = source.expression(place.1, place.2);
            for (operand, literal) in literals(&instruction.operation, source, &expression) {
                let description = format!("{} to {}", literal.old, literal.new);
                add(
                    literal.mutator,
                    (literal.token.start, literal.token.end),
                    literal.text,
                    description,
                    None,
                    Change::Operand(operand, literal.new),
                );
            }

            if let Operation::Call(call) = &instruction.operation
                && removable(call)
                && let Some(token) = called(call, source, &expression)
                && let Some(end) = source.call_end(&token)
            {
                let description = format!("call {} removed", source.text_of(&token));
                add("llvm.call.remove-void", (token.start, end), String::new(), description, Some(call.name.to_string()), Change::Remove);
            }

            if !found.is_empty() {
                changes.insert(line, (instruction, found));
            }
        }
    }
}

/// The token of a called function: its name is a part of the mangled one, with its length in front.
fn called(call: &Call, source: &Source, expression: &[Token]) -> Option<Token> {
    let symbol = call.name.trim_start_matches('@').trim_matches('"');
    let names = |t: &&Token| {
        let text = source.text_of(t);
        t.kind == Kind::Name && (symbol == text || symbol.contains(&format!("{}{text}", text.len()))) && source.call_end(t).is_some()
    };
    expression.iter().filter(names).next_back().copied()
}

fn removable(call: &Call) -> bool {
    call.kind == "void"
        && call.before.split(' ').all(|word| matches!(word, "call" | "invoke" | "tail" | "notail" | "void"))
        && !call.name.contains("panic")
        && call.arguments.iter().all(|a| !["metadata", "inalloca", "preallocated", "swift", "..."].iter().any(|w| a.contains(w)))
}

fn operator_name(operation: &Operation) -> String {
    match operation {
        Operation::Binary(b) if matches!(b.operator, "icmp" | "fcmp") => format!("{} {}", b.operator, predicate(b)),
        Operation::Binary(b) | Operation::Overflowing(b, _) => b.operator.to_string(),
        _ => "fneg".to_string(),
    }
}

/// The other results an operator can have: mutator, text in the source, name, and the instructions.
fn results(operation: &Operation, class: Class, text: &str) -> Vec<(&'static str, String, String, String)> {
    let (binary, checked) = match operation {
        Operation::Binary(binary) => (binary, None),
        Operation::Overflowing(binary, signed) => (binary, Some(*signed)),
        Operation::FloatNegate(kind, value) => {
            let same = format!("{{r}} = select i1 {{c}}, {kind} {value}, {kind} {value}");
            return vec![("llvm.unary.negate-removal", String::new(), "its operand".to_string(), same)];
        }
        _ => return Vec::new(),
    };
    let Binary { operator, kind, left, right, .. } = *binary;
    let is_float = ir::is_float(kind);
    let plain = |new: &str| format!("{{r}} = {new} {kind} {left}, {right}");
    // A checked operation gives a pair: the result and whether it overflowed.
    let paired = |new: &str| format!("{new}\n  {{r}} = insertvalue {{ {kind}, i1 }} zeroinitializer, {kind} %mut.x{{n}}, 0");
    let arithmetic = |new: &str| match checked {
        Some(signed) if matches!(new, "add" | "sub" | "mul") => {
            checked_call(new, signed, kind, left, right).replacen("call", "{r} = call", 1)
        }
        Some(_) => paired(&plain(new).replace("{r}", "%mut.x{n}")),
        None => plain(new),
    };
    let float = |new: &str| if is_float { format!("f{new}") } else { new.to_string() };
    let one = |id, replacement: String, new: String| vec![(id, replacement, new.clone(), arithmetic(&new))];
    match class {
        Class::Additive => {
            let new = float(if operator.ends_with("add") { "sub" } else { "add" });
            if text.contains('+') {
                one("llvm.arith.add-to-sub", text.replace('+', "-"), new)
            } else {
                one("llvm.arith.sub-to-add", text.replace('-', "+"), new)
            }
        }
        Class::Multiply if is_float => one("llvm.arith.mul-to-div", text.replace('*', "/"), "fdiv".to_string()),
        Class::Multiply => {
            // Dividing by zero stops the program, so it must not happen while the mutant is off.
            let new = if checked == Some(false) { "udiv" } else { "sdiv" };
            let result = if checked.is_some() { "%mut.x{n}" } else { "{r}" };
            let divide = format!("%mut.d{{n}} = select i1 {{c}}, {kind} {right}, {kind} 1\n  {result} = {new} {kind} {left}, %mut.d{{n}}");
            let code = if checked.is_some() { paired(&divide) } else { divide };
            vec![("llvm.arith.mul-to-div", text.replace('*', "/"), new.to_string(), code)]
        }
        Class::Divide => one("llvm.arith.div-to-mul", text.replace('/', "*"), float("mul")),
        Class::Remainder => one("llvm.arith.rem-to-mul", text.replace('%', "*"), float("mul")),
        Class::BitAnd => one("llvm.bitwise.and-to-or", text.replace('&', "|"), "or".to_string()),
        Class::BitOr => one("llvm.bitwise.or-to-and", text.replace('|', "&"), "and".to_string()),
        Class::BitXor => one("llvm.bitwise.xor-to-and", text.replace('^', "&"), "and".to_string()),
        Class::ShiftLeft => one("llvm.bitwise.shl-to-shr", text.replace('<', ">"), "lshr".to_string()),
        Class::ShiftRight => one("llvm.bitwise.shr-to-shl", text.replace('>', "<"), "shl".to_string()),
        Class::Negate | Class::Not => {
            let (id, value) = if class == Class::Negate { ("llvm.unary.negate-removal", right) } else { ("llvm.unary.not-removal", left) };
            let same = format!("{{r}} = select i1 {{c}}, {kind} {value}, {kind} {value}");
            let code = if checked.is_some() { paired(&same.replace("{r}", "%mut.x{n}")) } else { same };
            vec![(id, String::new(), "its operand".to_string(), code)]
        }
        Class::Equality => {
            let equal = matches!(predicate(binary), "eq" | "oeq" | "ueq");
            let new = match (is_float, equal) {
                (false, true) => "ne",
                (false, false) => "eq",
                (true, true) => "une",
                (true, false) => "oeq",
            };
            let (id, replacement) = if text == "==" { ("llvm.compare.eq-to-ne", "!=") } else { ("llvm.compare.ne-to-eq", "==") };
            vec![(id, replacement.to_string(), format!("{operator} {new}"), plain(&format!("{operator} {new}")))]
        }
        Class::Relational => {
            let Some((boundary, negated)) = comparison(predicate(binary)) else { return Vec::new() };
            let (boundary_id, boundary_text, negated_id, negated_text) = match text {
                "<" => ("llvm.compare.lt-to-le", "<=", "llvm.compare.lt-to-ge", ">="),
                "<=" => ("llvm.compare.le-to-lt", "<", "llvm.compare.le-to-gt", ">"),
                ">" => ("llvm.compare.gt-to-ge", ">=", "llvm.compare.gt-to-le", "<="),
                _ => ("llvm.compare.ge-to-gt", ">", "llvm.compare.ge-to-lt", "<"),
            };
            [(boundary_id, boundary_text, boundary), (negated_id, negated_text, negated)]
                .map(|(id, text, new)| (id, text.to_string(), format!("{operator} {new}"), plain(&format!("{operator} {new}"))))
                .to_vec()
        }
    }
}

fn checked_call(operator: &str, signed: bool, kind: &str, left: &str, right: &str) -> String {
    let sign = if signed { 's' } else { 'u' };
    format!("call {{ {kind}, i1 }} @llvm.{sign}{operator}.with.overflow.{kind}({kind} {left}, {kind} {right})")
}

struct Literal {
    token: Token,
    mutator: &'static str,
    text: String,
    old: String,
    new: String,
}

/// The constants of an instruction that are literals of the source, by operand.
fn literals(operation: &Operation, source: &Source, expression: &[Token]) -> Vec<(usize, Literal)> {
    let mut found = Vec::new();
    match operation {
        Operation::Binary(b) | Operation::Overflowing(b, _) => {
            let Some(class) = Class::of(operation).filter(|c| !matches!(c, Class::Not | Class::Negate)) else { return found };
            let kinds = if matches!(class, Class::Relational | Class::Equality) {
                vec![Kind::Relational, Kind::Equality]
            } else {
                vec![class.token()]
            };
            // The number has to be beside the operator. The one before it may be before the place, which is the operator's.
            let first = expression.first().map_or(0, |t| source.tokens.partition_point(|o| o.start < t.start));
            let tokens = source.tokens[first.saturating_sub(2)..first].iter().chain(expression).copied().collect::<Vec<_>>();
            let beside = |i: usize, left: bool| {
                if left {
                    return tokens.get(i + 1).is_some_and(|t| kinds.contains(&t.kind));
                }

                let before = if i > 0 && tokens[i - 1].kind == Kind::Negate { i.checked_sub(2) } else { i.checked_sub(1) };
                before.is_some_and(|b| kinds.contains(&tokens[b].kind))
            };
            for (operand, value) in [b.left, b.right].into_iter().enumerate() {
                let literal =
                    (0..tokens.len()).filter(|i| beside(*i, operand == 0)).find_map(|i| literal(b.kind, value, source, &tokens, i));
                found.extend(literal.map(|l| (operand, l)));
            }
        }
        Operation::Use(_, kind, value, _) => {
            let alone = |i: usize| {
                let next = expression.get(i + 1).is_some_and(|t| OPERATORS.contains(&t.kind));
                let before = if i > 0 && expression[i - 1].kind == Kind::Negate { i.checked_sub(2) } else { i.checked_sub(1) };
                !next && !before.is_some_and(|b| OPERATORS.contains(&expression[b].kind))
            };
            let literal = (0..expression.len()).filter(|i| alone(*i)).find_map(|i| literal(kind, value, source, expression, i));
            found.extend(literal.map(|l| (0, l)));
        }
        Operation::Call(call) => {
            let Some(name) = called(call, source, expression) else { return found };
            // The object a method is called on, and where a struct is returned, come before the arguments of the source.
            let given = arguments(source, &name);
            let Some(hidden) = call.arguments.len().checked_sub(given.len()) else { return found };
            for (i, tokens) in given.iter().enumerate() {
                let operand = hidden + i;
                let (kind, _) = ir::split_type(call.arguments[operand]);
                let value = call.arguments[operand].rsplit(' ').next().unwrap_or("");
                let at = tokens.len().saturating_sub(1);
                let whole = tokens.len() == 1 || tokens.len() == 2 && tokens[0].kind == Kind::Negate;
                if whole && (ir::is_integer(kind) || ir::is_float(kind)) {
                    found.extend(literal(kind, value, source, tokens, at).map(|l| (operand, l)));
                }
            }
        }
        Operation::FloatNegate(..) => {}
    }

    found
}

/// The tokens of each argument of the call whose name is given.
fn arguments(source: &Source, name: &Token) -> Vec<Vec<Token>> {
    let at = source.tokens.partition_point(|t| t.start < name.end);
    let mut found: Vec<Vec<Token>> = Vec::new();
    let mut depth = 0;
    for token in &source.tokens[at..] {
        match token.kind {
            Kind::Open => depth += 1,
            Kind::Close => depth -= 1,
            _ => {}
        }

        if depth == 0 {
            break;
        }

        if depth == 1 && token.kind == Kind::Stop {
            found.push(Vec::new());
        } else if !(depth == 1 && token.kind == Kind::Open && found.is_empty()) {
            if found.is_empty() {
                found.push(Vec::new());
            }

            found.last_mut().unwrap().push(*token);
        }
    }

    found
}

/// The mutant of the literal at `tokens[i]`, when it has the value of an operand.
fn literal(kind: &str, value: &str, source: &Source, tokens: &[Token], i: usize) -> Option<Literal> {
    let token = tokens[i];
    let text = source.text_of(&token);
    let negative = i > 0 && tokens[i - 1].kind == Kind::Negate;
    let made = |mutator, text: String, new: String| Some(Literal { token, mutator, text, old: value.to_string(), new });
    if ir::is_float(kind) {
        let written = source::float(text).filter(|_| token.kind == Kind::Number)?;
        let signed = |v: f64| if negative { -v } else { v };
        let old = ir::float(value)?;
        let same = old == signed(written) || old == signed(written) as f32 as f64;
        let dot = if text.contains('.') { ".0" } else { "" };
        let next = written + 1.0;
        let shown = if next.fract() == 0.0 { format!("{next}{dot}") } else { next.to_string() };
        return same.then(|| made("llvm.number.increment", shown, ir::write_float(kind, signed(next))))?;
    }

    let old = ir::integer(value)?;
    let bits: u32 = kind[1..].parse().ok()?;
    match token.kind {
        Kind::True if old & 1 == 1 && bits <= 8 => {
            made("llvm.boolean.true-to-false", "false".to_string(), if bits == 1 { "false" } else { "0" }.to_string())
        }
        Kind::False if old == 0 && bits <= 8 => {
            made("llvm.boolean.false-to-true", "true".to_string(), if bits == 1 { "true" } else { "1" }.to_string())
        }
        Kind::Number if bits > 1 => {
            let written = source::integer(text)?;
            let new = if negative { -(written + 1) } else { written + 1 };
            // Large unsigned numbers are written as negative ones.
            let shown = if negative { -written } else { written };
            let same = shown == old as i128 || shown - (1i128 << bits) == old as i128;
            (same && new < 1i128 << bits).then(|| made("llvm.number.increment", (written + 1).to_string(), new.to_string()))?
        }
        _ => None,
    }
}

/// The module with every mutant.
fn write(text: &str, changes: &BTreeMap<usize, (Instruction, Vec<(u64, Change)>)>) -> String {
    let mut out = String::with_capacity(text.len() * 5 / 4);
    if changes.is_empty() {
        return text.to_string();
    }

    let mut declared: BTreeSet<String> = BTreeSet::new();
    let mut next = 0;
    for (number, line) in text.lines().enumerate() {
        match changes.get(&number) {
            Some((instruction, changes)) => write_instruction(&mut out, instruction, changes, &mut next, &mut declared),
            None => {
                out.push_str(line);
                out.push('\n');
            }
        }
    }

    out.push_str(include_str!("runtime.ll"));
    declared.extend(
        [
            "declare ptr @getenv(ptr)",
            "declare i64 @strtoull(ptr, ptr, i32)",
            "declare i32 @open(ptr, i32, ...)",
            "declare ptr @mmap(ptr, i64, i32, i32, i32, i64)",
            "declare void @_exit(i32)",
        ]
        .map(str::to_string),
    );
    for item in declared {
        // A declaration may be there already.
        let name = item.strip_prefix("declare").and_then(|d| Some(&d[d.find('@')?..=d.find('(')?]));
        if !name.is_some_and(|n| text.lines().any(|l| (l.starts_with("declare ") || l.starts_with("define ")) && l.contains(n))) {
            let _ = writeln!(out, "{item}");
        }
    }

    out
}

fn write_instruction(
    out: &mut String,
    instruction: &Instruction,
    changes: &[(u64, Change)],
    next: &mut usize,
    declared: &mut BTreeSet<String>,
) {
    let debug = format!(", !dbg {}", instruction.location);
    let mut line = |text: &str| {
        let _ = writeln!(out, "  {}", text.replace('\n', &format!("{debug}\n")));
    };
    let numbers: Vec<usize> = changes
        .iter()
        .map(|_| {
            *next += 1;
            *next
        })
        .collect();
    for ((switch, _), n) in changes.iter().zip(&numbers) {
        line(&format!("%mut.c{n} = call i1 @__mutate_on(i64 {switch}){debug}"));
    }

    // Other operands first: the instruction and the ones in its place then use them.
    let mut values: BTreeMap<usize, String> = BTreeMap::new();
    let mut called = None;
    for ((_, change), n) in changes.iter().zip(&numbers) {
        match (change, &instruction.operation) {
            (Change::Operand(operand, new), operation) => {
                let (kind, old) = match operation {
                    Operation::Binary(b) | Operation::Overflowing(b, _) => (b.kind, [b.left, b.right][*operand]),
                    Operation::Use(_, kind, value, _) => (*kind, *value),
                    Operation::Call(call) => {
                        (ir::split_type(call.arguments[*operand]).0, call.arguments[*operand].rsplit(' ').next().unwrap_or(""))
                    }
                    Operation::FloatNegate(kind, value) => (*kind, *value),
                };
                let old = values.get(operand).map_or(old, String::as_str);
                line(&format!("%mut.v{n} = select i1 %mut.c{n}, {kind} {new}, {kind} {old}{debug}"));
                values.insert(*operand, format!("%mut.v{n}"));
            }
            (Change::Remove, Operation::Call(call)) => {
                let kinds = call.arguments.iter().map(|a| ir::split_type(a).0).collect::<Vec<_>>().join(", ");
                let digest = Sha256::digest(&kinds);
                let nothing = format!("@__mutate_nothing.{}", digest[..8].iter().map(|b| format!("{b:02x}")).collect::<String>());
                declared.insert(format!("define linkonce_odr hidden void {nothing}({kinds}) nounwind noinline {{\n  ret void\n}}"));
                line(&format!("%mut.f{n} = select i1 %mut.c{n}, ptr {nothing}, ptr {}{debug}", call.name));
                called = Some(format!("%mut.f{n}"));
            }
            _ => {}
        }
    }

    let value = |operand: usize, old: &str| values.get(&operand).cloned().unwrap_or_else(|| old.to_string());
    let (body, kind) = match &instruction.operation {
        Operation::Binary(b) => {
            let flags = if b.flags.is_empty() { String::new() } else { format!("{} ", b.flags) };
            let kind = if matches!(b.operator, "icmp" | "fcmp") { "i1" } else { b.kind };
            (format!("{} {flags}{} {}, {}", b.operator, b.kind, value(0, b.left), value(1, b.right)), kind.to_string())
        }
        Operation::Overflowing(b, signed) => {
            (checked_call(b.operator, *signed, b.kind, &value(0, b.left), &value(1, b.right)), format!("{{ {}, i1 }}", b.kind))
        }
        Operation::FloatNegate(kind, value) => (format!("fneg {kind} {value}"), kind.to_string()),
        Operation::Use(what, kind, old, after) => (format!("{what} {kind} {}{after}", value(0, old)), String::new()),
        Operation::Call(call) => {
            let arguments: Vec<String> = call
                .arguments
                .iter()
                .enumerate()
                .map(|(i, a)| match values.get(&i) {
                    Some(new) => format!("{} {new}", &a[..a.rfind(' ').unwrap_or(0)]),
                    None => a.to_string(),
                })
                .collect();
            let name = called.as_deref().unwrap_or(call.name);
            (format!("{} {name}({}){}", call.before, arguments.join(", "), call.after), String::new())
        }
    };

    let results: Vec<(usize, &String)> = changes
        .iter()
        .zip(&numbers)
        .filter_map(|((_, change), n)| match change {
            Change::Result(code) => Some((*n, code)),
            _ => None,
        })
        .collect();
    let metadata = instruction.metadata;
    let Some(result) = instruction.result else {
        line(&format!("{body}{metadata}"));
        return;
    };
    if results.is_empty() {
        line(&format!("{result} = {body}{metadata}"));
        return;
    }

    let first = results[0].0;
    line(&format!("%mut.o{first} = {body}{metadata}"));
    let mut current = format!("%mut.o{first}");
    for (at, (n, code)) in results.iter().enumerate() {
        // The other results are computed from the source's operands: one mutant is on at a time.
        let code = code.replace("{r}", &format!("%mut.r{n}")).replace("{c}", &format!("%mut.c{n}")).replace("{n}", &n.to_string());
        for intrinsic in code.split('@').skip(1).filter(|c| c.starts_with("llvm.")) {
            let name = &intrinsic[..intrinsic.find('(').unwrap_or(0)];
            let kind = name.rsplit('.').next().unwrap_or("");
            declared.insert(format!("declare {{ {kind}, i1 }} @{name}({kind}, {kind})"));
        }

        line(&format!("{code}{debug}"));
        let name = if at + 1 == results.len() { result.to_string() } else { format!("%mut.s{n}") };
        line(&format!("{name} = select i1 %mut.c{n}, {kind} %mut.r{n}, {kind} {current}{debug}"));
        current = name;
    }
}
