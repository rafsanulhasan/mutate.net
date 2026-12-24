//! Finds the mutants of one or more modules built from the same sources. An instruction becomes a mutant when the debug
//! information places it in a source file of the project and the source has, at that place, an operator the instruction
//! can have been compiled from. The mutant is the operator: every instruction it was compiled to (a generic function's
//! copies, an inlined function, the same code in a second test module) belongs to one mutant and changes together.

use std::collections::{BTreeMap, HashMap, HashSet};
use std::path::{Path, PathBuf};

use anyhow::{Context, Result};
use globset::{GlobSet, GlobSetBuilder};
use serde::Serialize;
use sha2::{Digest, Sha256};
use wasm_encoder::{Encode, Instruction as Emit, ValType};
use wasmparser::Operator;

use crate::debug::DebugInfo;
use crate::module::{Instruction, Module};
use crate::mutators;
use crate::source::{self, Kind, Source, Token};

const DEFAULT_EXCLUDE: &[&str] = &[
    "**/target/**",
    "**/.git/**",
    "**/.mutate/**",
    "**/node_modules/**",
    "**/.cargo/**",
    "**/vendor/**",
    "**/tests/**",
    "**/test/**",
    "**/*_test.*",
    "**/*.test.*",
    "**/test_*",
    "**/benches/**",
];

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Location {
    pub start_line: u32,
    pub start_column: u32,
    pub end_line: u32,
    pub end_column: u32,
    /// UTF-16 offset, as .NET counts.
    pub span_start: u32,
    pub span_length: u32,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Mutant {
    pub id: u32,
    pub key: String,
    pub mutator_id: &'static str,
    pub description: String,
    pub file_path: String,
    pub location: Location,
    pub original_text: String,
    pub replacement_text: String,
    /// How many instructions change together, over all modules.
    pub instructions: usize,
}

/// What a mutant puts in the place of one instruction; it takes and leaves the same values on the stack.
pub struct Change {
    pub id: u32,
    pub code: Vec<u8>,
}

/// An instruction with mutants.
pub struct Site {
    pub start: usize,
    pub end: usize,
    pub parameters: Vec<ValType>,
    pub results: Vec<ValType>,
    pub changes: Vec<Change>,
}

/// Counts of the instructions looked at, to show how much the compiler added.
#[derive(Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Statistics {
    /// Instructions of a kind that can be mutated, in the project's files.
    pub candidates: usize,
    /// Of those, the ones that compute an address.
    pub addresses: usize,
    /// Of those, the ones with no operator in the source to come from.
    pub no_operator: usize,
    /// The ones that became part of a mutant.
    pub placed: usize,
}

#[derive(Default)]
pub struct Analysis {
    pub files: Vec<String>,
    pub mutants: Vec<Mutant>,
    /// Per module, per function (without the imported ones), its sites in order.
    pub sites: Vec<BTreeMap<usize, Vec<Site>>>,
    pub warnings: Vec<String>,
    pub statistics: Statistics,
}

pub struct Files {
    root: PathBuf,
    canonical: PathBuf,
    include: GlobSet,
    exclude: GlobSet,
}

impl Files {
    pub fn new(root: &Path, patterns: &[String]) -> Result<Self> {
        let mut include: Vec<&str> = patterns.iter().filter(|p| !p.starts_with('!')).map(String::as_str).collect();
        if include.is_empty() {
            include.push("**/*");
        }

        let exclude: Vec<&str> = DEFAULT_EXCLUDE.iter().copied().chain(patterns.iter().filter_map(|p| p.strip_prefix('!'))).collect();
        let set = |globs: &[&str]| -> Result<GlobSet> {
            let mut builder = GlobSetBuilder::new();
            for glob in globs {
                builder.add(globset::GlobBuilder::new(glob).literal_separator(true).build().with_context(|| glob.to_string())?);
            }

            Ok(builder.build()?)
        };
        Ok(Self {
            root: root.to_path_buf(),
            canonical: root.canonicalize().unwrap_or_else(|_| root.to_path_buf()),
            include: set(&include)?,
            exclude: set(&exclude)?,
        })
    }

    /// The path of a file in the project, relative to its root, with forward slashes; None for one outside it or left out.
    /// A relative path (a build with -ffile-prefix-map) starts from the root.
    fn relative(&self, path: &Path) -> Option<String> {
        let relative = path
            .strip_prefix(&self.root)
            .or_else(|_| path.strip_prefix(&self.canonical))
            .ok()
            .or_else(|| (!path.has_root() && !path.starts_with("..")).then_some(path))?;
        let relative = relative.components().map(|c| c.as_os_str().to_string_lossy()).collect::<Vec<_>>().join("/");
        (self.include.is_match(&relative) && !self.exclude.is_match(&relative)).then_some(relative)
    }
}

/// A replacement for one instruction, before it has an id.
struct Candidate {
    mutator: &'static str,
    token_start: usize,
    token_end: usize,
    replacement_text: String,
    description: String,
    code: Vec<u8>,
}

/// Where a candidate goes: module, function, instruction start and end, and the types it takes and leaves.
type Placement = (usize, usize, usize, usize, Vec<ValType>, Vec<ValType>, Vec<u8>);

pub fn analyze(modules: &[Module], files: &Files, exclude_mutators: &[String]) -> Result<Analysis> {
    let mut analysis = Analysis::default();
    let mut sources: BTreeMap<String, Source> = BTreeMap::new();
    let mut unreadable = HashSet::new();
    let mut found: BTreeMap<(String, usize, &'static str), (Candidate, Vec<Placement>)> = BTreeMap::new();
    let mut overflow_checks = false;
    for (m, module) in modules.iter().enumerate() {
        let debug = DebugInfo::read(module).context("its debug information cannot be read")?;
        let paths: Vec<Option<String>> = debug.files.iter().map(|f| files.relative(f)).collect();
        for path in paths.iter().flatten() {
            if !sources.contains_key(path) && !unreadable.contains(path) {
                match std::fs::read_to_string(files.root.join(path)) {
                    Ok(text) => {
                        sources.insert(path.clone(), Source::new(text));
                    }
                    Err(_) => {
                        unreadable.insert(path.clone());
                    }
                }
            }
        }

        overflow_checks |= module.names.values().any(|n| n.contains("panic_const_add_overflow"));
        let context = Context_ { module, debug: &debug, paths: &paths, sources: &sources };
        for f in 0..module.functions.len() {
            for (path, instruction, (parameters, results), candidate) in context.function(f, &mut analysis.statistics)? {
                if exclude_mutators.iter().any(|p| mutators::matches(p, candidate.mutator)) {
                    continue;
                }

                let placement = (m, f, instruction.0, instruction.1, parameters, results, candidate.code.clone());
                found.entry((path, candidate.token_start, candidate.mutator)).or_insert_with(|| (candidate, Vec::new())).1.push(placement);
            }
        }
    }

    if sources.is_empty() {
        analysis.warnings.push(
            "No debug information points to a source file of the project, so no instruction can be placed in it. Build with debug information (cargo: a profile with debug = true; clang: -g; not stripped)."
                .to_string(),
        );
    }

    if overflow_checks {
        analysis.warnings.push(
            "The module checks for integer overflow, so a mutated sum can panic where a release build would go on. Build it with -C overflow-checks=off to test what ships.".to_string(),
        );
    }

    let mut sites: Vec<BTreeMap<usize, BTreeMap<usize, Site>>> = modules.iter().map(|_| BTreeMap::new()).collect();
    let mut occurrences: HashMap<String, u32> = HashMap::new();
    for ((path, start, mutator), (candidate, placements)) in found {
        let id = analysis.mutants.len() as u32 + 1;
        let source = &sources[&path];
        let (start_line, start_column) = source.position(start);
        let (end_line, end_column) = source.position(candidate.token_end);
        let span_start = source.utf16_offset(start);
        let line = source.text.lines().nth(start_line as usize - 1).unwrap_or("").trim();
        let identity = format!("{path}\0{mutator}\0{line}");
        let occurrence = occurrences.entry(identity.clone()).or_default();
        *occurrence += 1;
        let key: String = Sha256::digest(format!("{identity}\0{occurrence}"))[..16].iter().map(|b| format!("{b:02x}")).collect();
        let instructions = placements.len();
        analysis.mutants.push(Mutant {
            id,
            key,
            mutator_id: mutator,
            description: candidate.description,
            file_path: path.clone(),
            location: Location {
                start_line,
                start_column,
                end_line,
                end_column,
                span_start,
                span_length: source.utf16_offset(candidate.token_end) - span_start,
            },
            original_text: source.text[start..candidate.token_end].to_string(),
            replacement_text: candidate.replacement_text,
            instructions,
        });
        analysis.statistics.placed += instructions;
        for (m, f, start, end, parameters, results, code) in placements {
            sites[m]
                .entry(f)
                .or_default()
                .entry(start)
                .or_insert_with(|| Site { start, end, parameters, results, changes: Vec::new() })
                .changes
                .push(Change { id, code });
        }
    }

    analysis.sites =
        sites.into_iter().map(|functions| functions.into_iter().map(|(f, s)| (f, s.into_values().collect())).collect()).collect();
    analysis.files = sources.into_keys().collect();
    Ok(analysis)
}

type Found = (String, (usize, usize), (Vec<ValType>, Vec<ValType>), Candidate);

struct Context_<'a> {
    module: &'a Module,
    debug: &'a DebugInfo,
    paths: &'a [Option<String>],
    sources: &'a BTreeMap<String, Source>,
}

impl Context_<'_> {
    fn function(&self, index: usize, statistics: &mut Statistics) -> Result<Vec<Found>> {
        let function = &self.module.functions[index];
        // Most functions of a module come from libraries: skip them before decoding.
        let after = self.debug.rows.partition_point(|r| r.end <= function.start as u64);
        if !self.debug.rows[after..].iter().take_while(|r| r.start < function.end as u64).any(|r| self.paths[r.file as usize].is_some()) {
            return Ok(Vec::new());
        }

        let instructions = self.module.instructions(function)?;
        let addresses = addresses(self.module, &instructions);
        // The instructions that can come from one place and one kind of operator, in the order they run.
        let mut groups: BTreeMap<(u32, u32, u32, Class), Vec<usize>> = BTreeMap::new();
        let mut panics = HashSet::new();
        for (i, instruction) in instructions.iter().enumerate() {
            let Some(row) = self.debug.row(instruction.start as u64) else { continue };
            let Some(source) = self.paths[row.file as usize].as_ref().and_then(|p| self.sources.get(p)) else { continue };
            let place = (row.file, row.line, row.column);
            if let Operator::Call { function_index } = instruction.operator
                && self.module.names.get(&function_index).is_some_and(|n| n.contains("panic"))
            {
                panics.insert(place);
            }

            let Some(mut class) = self.class(&instruction.operator) else { continue };
            if class == Class::Zero && self.negates_comparison(&instructions[..i]) {
                class = Class::Inverse;
            }

            if source.expression(row.line, 0).first().is_some_and(|t| source.is_test(t.start)) {
                continue;
            }

            if class != Class::Call {
                statistics.candidates += 1;
            }

            if addresses.contains(&i) || (matches!(class, Class::Integer(_)) && addresses.contains(&(i + 1))) {
                statistics.addresses += 1;
                continue;
            }

            groups.entry((place.0, place.1, place.2, class)).or_default().push(i);
        }

        let mut found = Vec::new();
        for ((file, line, column, class), members) in groups {
            let path = self.paths[file as usize].as_ref().unwrap();
            let source = &self.sources[path];
            let expression = source.expression(line, column);
            for (tokens, members) in self.pair(&class, &members, &instructions, source, &expression) {
                if tokens.is_empty() {
                    statistics.no_operator += members.len();
                    continue;
                }

                // A bounds, overflow or zero check compares before the code's own comparison does.
                let checks = if matches!(class, Class::Relational | Class::Equality) && panics.contains(&(file, line, column)) {
                    members.len().saturating_sub(tokens.len())
                } else {
                    0
                };
                statistics.no_operator += checks;
                for (n, i) in members[checks..].iter().enumerate() {
                    let instruction = &instructions[*i];
                    let types = types(self.module, &instruction.operator);
                    for candidate in self.candidates(&instruction.operator, source, &tokens[n % tokens.len()]) {
                        found.push((path.clone(), (instruction.start, instruction.end), types.clone(), candidate));
                    }
                }
            }
        }

        Ok(found)
    }

    /// Splits a place's instructions of one class by the operators they can come from.
    fn pair(
        &self,
        class: &Class,
        members: &[usize],
        instructions: &[Instruction],
        source: &Source,
        expression: &[Token],
    ) -> Vec<(Vec<Token>, Vec<usize>)> {
        let of = |kinds: &[Kind]| expression.iter().filter(|t| kinds.contains(&t.kind)).copied().collect::<Vec<_>>();
        let tokens = match class {
            Class::Additive => of(&[Kind::Additive]),
            Class::Multiply => of(&[Kind::Multiply]),
            Class::Divide => of(&[Kind::Divide]),
            Class::Remainder => of(&[Kind::Remainder]),
            Class::BitAnd => of(&[Kind::BitAnd]),
            Class::BitOr => of(&[Kind::BitOr]),
            Class::ShiftLeft => of(&[Kind::ShiftLeft]),
            Class::ShiftRight => of(&[Kind::ShiftRight]),
            Class::Relational => of(&[Kind::Relational]),
            Class::Equality => of(&[Kind::Equality]),
            Class::Negate => of(&[Kind::Negate]),
            // !x is x == 0, or x ^ -1 on a bool.
            Class::Zero => match of(&[Kind::Equality]) {
                equal if equal.is_empty() => of(&[Kind::Not]),
                equal => equal,
            },
            Class::Inverse => of(&[Kind::Not]),
            Class::BitXor => match of(&[Kind::BitXor]) {
                xor if xor.is_empty() => {
                    let not = |i: &usize| *i > 0 && matches!(instructions[*i - 1].operator, Operator::I32Const { value: -1 | 1 });
                    return vec![
                        (of(&[Kind::Not]), members.iter().copied().filter(not).collect()),
                        (Vec::new(), members.iter().copied().filter(|i| !not(i)).collect()),
                    ];
                }
                xor => xor,
            },
            Class::Integer(value) => {
                let mut literals: Vec<Token> = Vec::new();
                for (i, token) in expression.iter().enumerate() {
                    let negative = i > 0 && expression[i - 1].kind == Kind::Negate;
                    let literal = match token.kind {
                        Kind::Number => source::integer(source.text_of(token)).map(|v| if negative { -v } else { v }),
                        Kind::True => Some(1),
                        Kind::False => Some(0),
                        _ => None,
                    };
                    if literal == Some(*value as i128) {
                        literals.push(*token);
                    }
                }

                // A mask keeps one bit of a bool; it is no constant of the code unless the code has the operator.
                if of(&[Kind::BitAnd]).is_empty() {
                    let mask =
                        |i: &usize| matches!(instructions.get(*i + 1).map(|n| &n.operator), Some(Operator::I32And | Operator::I64And));
                    return vec![
                        (Vec::new(), members.iter().copied().filter(mask).collect()),
                        (literals, members.iter().copied().filter(|i| !mask(i)).collect()),
                    ];
                }

                literals
            }
            Class::Float(bits) => {
                let mut literals = Vec::new();
                for token in expression.iter().filter(|t| t.kind == Kind::Number) {
                    if source::float(source.text_of(token))
                        .is_some_and(|v| v == f64::from_bits(*bits).abs() || (v as f32) as f64 == f64::from_bits(*bits).abs())
                    {
                        literals.push(*token);
                    }
                }

                literals
            }
            Class::Call => {
                let mut by_name: BTreeMap<String, Vec<usize>> = BTreeMap::new();
                for i in members {
                    if let Some(name) = self.void_callee(&instructions[*i].operator) {
                        by_name.entry(name).or_default().push(*i);
                    }
                }

                return by_name
                    .into_iter()
                    .map(|(name, members)| {
                        (
                            expression
                                .iter()
                                .filter(|t| t.kind == Kind::Name && source.text_of(t) == name && source.call_end(t).is_some())
                                .copied()
                                .collect(),
                            members,
                        )
                    })
                    .collect();
            }
        };
        vec![(tokens, members.to_vec())]
    }

    fn class(&self, operator: &Operator) -> Option<Class> {
        use Operator::*;
        Some(match operator {
            I32Add | I32Sub | I64Add | I64Sub | F32Add | F32Sub | F64Add | F64Sub => Class::Additive,
            I32Mul | I64Mul | F32Mul | F64Mul => Class::Multiply,
            I32DivS | I32DivU | I64DivS | I64DivU | F32Div | F64Div => Class::Divide,
            I32RemS | I32RemU | I64RemS | I64RemU => Class::Remainder,
            I32And | I64And => Class::BitAnd,
            I32Or | I64Or => Class::BitOr,
            I32Xor | I64Xor => Class::BitXor,
            I32Shl | I64Shl => Class::ShiftLeft,
            I32ShrS | I32ShrU | I64ShrS | I64ShrU => Class::ShiftRight,
            I32Eq | I32Ne | I64Eq | I64Ne | F32Eq | F32Ne | F64Eq | F64Ne => Class::Equality,
            I32Eqz | I64Eqz => Class::Zero,
            F32Neg | F64Neg => Class::Negate,
            I32Const { value } => Class::Integer(*value as i64),
            I64Const { value } => Class::Integer(*value),
            F32Const { value } => Class::Float((f32::from_bits(value.bits()) as f64).to_bits()),
            F64Const { value } => Class::Float(value.bits()),
            Call { .. } => {
                self.void_callee(operator)?;
                Class::Call
            }
            other => {
                comparison(other)?;
                Class::Relational
            }
        })
    }

    /// Whether the value the instructions before leave on the stack is a comparison's, with or without a mask to one bit.
    fn negates_comparison(&self, before: &[Instruction]) -> bool {
        let comparison = match before {
            [.., value, one, and] if matches!((&one.operator, &and.operator), (Operator::I32Const { value: 1 }, Operator::I32And)) => value,
            [.., value] => value,
            [] => return false,
        };
        matches!(self.class(&comparison.operator), Some(Class::Relational | Class::Equality | Class::Zero))
    }

    /// The name of a called function of the project that returns nothing, by its declaration rather than its signature:
    /// a function that returns a struct writes it through a pointer.
    fn void_callee(&self, operator: &Operator) -> Option<String> {
        let Operator::Call { function_index } = operator else { return None };
        let function = &self.module.functions[(*function_index as usize).checked_sub(self.module.imported_functions)?];
        let (_, results) = self.module.function_signature(*function_index)?;
        let after = self.debug.rows.partition_point(|r| r.end <= function.code as u64);
        let row = self.debug.rows.get(after).filter(|r| r.start < function.end as u64)?;
        self.paths[row.file as usize].as_ref()?;
        // Compilers count the function's start with or without the size in front of it.
        let program = (function.start.saturating_sub(5)..=function.start).rev().find_map(|at| self.debug.subprograms.get(&(at as u64)))?;
        (results == 0 && !program.returns_value).then(|| program.name.split('<').next().unwrap_or("").to_string())
    }

    fn candidates(&self, operator: &Operator, source: &Source, token: &Token) -> Vec<Candidate> {
        let text = source.text_of(token);
        let mut found = Vec::new();
        let mut add = |mutator, replacement: &str, description: String, code: &[Emit]| {
            let mut bytes = Vec::new();
            for instruction in code {
                instruction.encode(&mut bytes);
            }

            found.push(Candidate {
                mutator,
                token_start: token.start,
                token_end: token.end,
                replacement_text: replacement.to_string(),
                description,
                code: bytes,
            });
        };
        let to = |new: &str| format!("{} to {new}", name(operator));
        let instead = |code: &Emit| to(&emit_name(code));
        use Operator::*;
        match operator {
            I32Add | I64Add | F32Add | F64Add | I32Sub | I64Sub | F32Sub | F64Sub => {
                let code = match operator {
                    I32Add => Emit::I32Sub,
                    I64Add => Emit::I64Sub,
                    F32Add => Emit::F32Sub,
                    F64Add => Emit::F64Sub,
                    I32Sub => Emit::I32Add,
                    I64Sub => Emit::I64Add,
                    F32Sub => Emit::F32Add,
                    _ => Emit::F64Add,
                };
                let (id, from, new) =
                    if text.contains('+') { ("wasm.arith.add-to-sub", '+', "-") } else { ("wasm.arith.sub-to-add", '-', "+") };
                add(id, &text.replace(from, new), instead(&code), &[code]);
            }
            I32Mul | I64Mul | F32Mul | F64Mul => {
                let code = match operator {
                    I32Mul => Emit::I32DivS,
                    I64Mul => Emit::I64DivS,
                    F32Mul => Emit::F32Div,
                    _ => Emit::F64Div,
                };
                add("wasm.arith.mul-to-div", &text.replace('*', "/"), instead(&code), &[code]);
            }
            I32DivS | I32DivU | I64DivS | I64DivU | F32Div | F64Div => {
                let code = match operator {
                    I32DivS | I32DivU => Emit::I32Mul,
                    I64DivS | I64DivU => Emit::I64Mul,
                    F32Div => Emit::F32Mul,
                    _ => Emit::F64Mul,
                };
                add("wasm.arith.div-to-mul", &text.replace('/', "*"), instead(&code), &[code]);
            }
            I32RemS | I32RemU => add("wasm.arith.rem-to-mul", &text.replace('%', "*"), to("i32.mul"), &[Emit::I32Mul]),
            I64RemS | I64RemU => add("wasm.arith.rem-to-mul", &text.replace('%', "*"), to("i64.mul"), &[Emit::I64Mul]),
            I32And => add("wasm.bitwise.and-to-or", &text.replace('&', "|"), to("i32.or"), &[Emit::I32Or]),
            I64And => add("wasm.bitwise.and-to-or", &text.replace('&', "|"), to("i64.or"), &[Emit::I64Or]),
            I32Or => add("wasm.bitwise.or-to-and", &text.replace('|', "&"), to("i32.and"), &[Emit::I32And]),
            I64Or => add("wasm.bitwise.or-to-and", &text.replace('|', "&"), to("i64.and"), &[Emit::I64And]),
            I32Xor if token.kind == Kind::Not => add("wasm.unary.not-removal", "", to("nothing"), &[Emit::Drop]),
            I32Xor => add("wasm.bitwise.xor-to-and", &text.replace('^', "&"), to("i32.and"), &[Emit::I32And]),
            I64Xor => add("wasm.bitwise.xor-to-and", &text.replace('^', "&"), to("i64.and"), &[Emit::I64And]),
            I32Shl => add("wasm.bitwise.shl-to-shr", &text.replace('<', ">"), to("i32.shr_u"), &[Emit::I32ShrU]),
            I64Shl => add("wasm.bitwise.shl-to-shr", &text.replace('<', ">"), to("i64.shr_u"), &[Emit::I64ShrU]),
            I32ShrS | I32ShrU => add("wasm.bitwise.shr-to-shl", &text.replace('>', "<"), to("i32.shl"), &[Emit::I32Shl]),
            I64ShrS | I64ShrU => add("wasm.bitwise.shr-to-shl", &text.replace('>', "<"), to("i64.shl"), &[Emit::I64Shl]),
            I32Eq | I32Ne | I64Eq | I64Ne | F32Eq | F32Ne | F64Eq | F64Ne | I32Eqz | I64Eqz => {
                let code: Vec<Emit> = match operator {
                    I32Eq => vec![Emit::I32Ne],
                    I32Ne => vec![Emit::I32Eq],
                    I64Eq => vec![Emit::I64Ne],
                    I64Ne => vec![Emit::I64Eq],
                    F32Eq => vec![Emit::F32Ne],
                    F32Ne => vec![Emit::F32Eq],
                    F64Eq => vec![Emit::F64Ne],
                    F64Ne => vec![Emit::F64Eq],
                    I32Eqz => vec![Emit::I32Const(0), Emit::I32Ne],
                    _ => vec![Emit::I64Const(0), Emit::I64Ne],
                };
                let (id, new) = match text {
                    "==" => ("wasm.compare.eq-to-ne", "!="),
                    "!=" => ("wasm.compare.ne-to-eq", "=="),
                    _ => ("wasm.unary.not-removal", ""),
                };
                add(id, new, instead(&code[code.len() - 1]), &code);
            }
            F32Neg | F64Neg => add("wasm.unary.negate-removal", "", to("nothing"), &[]),
            I32Const { value } if token.kind == Kind::True => {
                add("wasm.boolean.true-to-false", "false", format!("i32.const {value} to 0"), &[Emit::I32Const(0)])
            }
            I32Const { value } if token.kind == Kind::False => {
                add("wasm.boolean.false-to-true", "true", format!("i32.const {value} to 1"), &[Emit::I32Const(1)])
            }
            I32Const { value } => {
                let new = value.wrapping_add(1);
                add(
                    "wasm.number.increment",
                    &new.unsigned_abs().to_string(),
                    format!("i32.const {value} to {new}"),
                    &[Emit::I32Const(new)],
                );
            }
            I64Const { value } if token.kind == Kind::Number => {
                let new = value.wrapping_add(1);
                add(
                    "wasm.number.increment",
                    &new.unsigned_abs().to_string(),
                    format!("i64.const {value} to {new}"),
                    &[Emit::I64Const(new)],
                );
            }
            F32Const { value } => {
                let value = f32::from_bits(value.bits());
                add(
                    "wasm.number.increment",
                    &(value + 1.0).abs().to_string(),
                    format!("f32.const {value} to {}", value + 1.0),
                    &[Emit::F32Const((value + 1.0).into())],
                );
            }
            F64Const { value } => {
                let value = f64::from_bits(value.bits());
                add(
                    "wasm.number.increment",
                    &(value + 1.0).abs().to_string(),
                    format!("f64.const {value} to {}", value + 1.0),
                    &[Emit::F64Const((value + 1.0).into())],
                );
            }
            Call { function_index } => {
                let end = source.call_end(token).unwrap_or(token.end);
                let (parameters, _) = types(self.module, operator);
                let mut code = Vec::new();
                for _ in 0..parameters.len() {
                    Emit::Drop.encode(&mut code);
                }

                let name = self.module.names.get(function_index).map_or(text, String::as_str);
                found.push(Candidate {
                    mutator: "wasm.call.remove-void",
                    token_start: token.start,
                    token_end: end,
                    replacement_text: String::new(),
                    description: format!("call {name} removed"),
                    code,
                });
            }
            other => {
                let Some((boundary, negated)) = comparison(other) else { return found };
                let (boundary_id, boundary_text, negated_id, negated_text) = match text {
                    "<" => ("wasm.compare.lt-to-le", "<=", "wasm.compare.lt-to-ge", ">="),
                    "<=" => ("wasm.compare.le-to-lt", "<", "wasm.compare.le-to-gt", ">"),
                    ">" => ("wasm.compare.gt-to-ge", ">=", "wasm.compare.gt-to-le", "<="),
                    _ => ("wasm.compare.ge-to-gt", ">", "wasm.compare.ge-to-lt", "<"),
                };
                add(boundary_id, boundary_text, instead(&boundary), &[boundary]);
                add(negated_id, negated_text, instead(&negated), &[negated]);
            }
        }

        found
    }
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
    Zero,
    /// An x == 0 where x is a comparison: a jump over the code it guards, or a ! in the source.
    Inverse,
    Negate,
    Integer(i64),
    Float(u64),
    Call,
}

/// An ordering comparison with its boundary moved, and negated.
fn comparison(operator: &Operator) -> Option<(Emit<'static>, Emit<'static>)> {
    use Operator::*;
    Some(match operator {
        I32LtS => (Emit::I32LeS, Emit::I32GeS),
        I32LtU => (Emit::I32LeU, Emit::I32GeU),
        I32LeS => (Emit::I32LtS, Emit::I32GtS),
        I32LeU => (Emit::I32LtU, Emit::I32GtU),
        I32GtS => (Emit::I32GeS, Emit::I32LeS),
        I32GtU => (Emit::I32GeU, Emit::I32LeU),
        I32GeS => (Emit::I32GtS, Emit::I32LtS),
        I32GeU => (Emit::I32GtU, Emit::I32LtU),
        I64LtS => (Emit::I64LeS, Emit::I64GeS),
        I64LtU => (Emit::I64LeU, Emit::I64GeU),
        I64LeS => (Emit::I64LtS, Emit::I64GtS),
        I64LeU => (Emit::I64LtU, Emit::I64GtU),
        I64GtS => (Emit::I64GeS, Emit::I64LeS),
        I64GtU => (Emit::I64GeU, Emit::I64LeU),
        I64GeS => (Emit::I64GtS, Emit::I64LtS),
        I64GeU => (Emit::I64GtU, Emit::I64LtU),
        F32Lt => (Emit::F32Le, Emit::F32Ge),
        F32Le => (Emit::F32Lt, Emit::F32Gt),
        F32Gt => (Emit::F32Ge, Emit::F32Le),
        F32Ge => (Emit::F32Gt, Emit::F32Lt),
        F64Lt => (Emit::F64Le, Emit::F64Ge),
        F64Le => (Emit::F64Lt, Emit::F64Gt),
        F64Gt => (Emit::F64Ge, Emit::F64Le),
        F64Ge => (Emit::F64Gt, Emit::F64Lt),
        _ => return None,
    })
}

/// The values a mutated instruction takes from the stack and leaves there.
fn types(module: &Module, operator: &Operator) -> (Vec<ValType>, Vec<ValType>) {
    let text = name(operator);
    let operand = match text.split(['.', '_']).next() {
        Some("i32") => ValType::I32,
        Some("i64") => ValType::I64,
        Some("f32") => ValType::F32,
        _ => ValType::F64,
    };
    match operator {
        Operator::Call { function_index } => {
            let ty = &module.types[module.function_types[*function_index as usize] as usize];
            match &ty.composite_type.inner {
                wasmparser::CompositeInnerType::Func(f) => (f.params().iter().filter_map(value_type).collect(), Vec::new()),
                _ => (Vec::new(), Vec::new()),
            }
        }
        Operator::I32Const { .. } | Operator::I64Const { .. } | Operator::F32Const { .. } | Operator::F64Const { .. } => {
            (Vec::new(), vec![operand])
        }
        Operator::I32Eqz | Operator::I64Eqz => (vec![operand], vec![ValType::I32]),
        Operator::F32Neg | Operator::F64Neg => (vec![operand], vec![operand]),
        _ => {
            let compares = ["eq", "ne", "lt", "le", "gt", "ge"].contains(&text.split(['.', '_']).nth(1).unwrap_or(""));
            (vec![operand; 2], vec![if compares { ValType::I32 } else { operand }])
        }
    }
}

fn value_type(ty: &wasmparser::ValType) -> Option<ValType> {
    Some(match ty {
        wasmparser::ValType::I32 => ValType::I32,
        wasmparser::ValType::I64 => ValType::I64,
        wasmparser::ValType::F32 => ValType::F32,
        wasmparser::ValType::F64 => ValType::F64,
        wasmparser::ValType::V128 => ValType::V128,
        _ => return None,
    })
}

/// `I32LtS` as WebAssembly's text format writes it: `i32.lt_s`.
fn dotted(debug: &str) -> String {
    let word = debug.split([' ', '(', '{']).next().unwrap_or(debug);
    if !word.starts_with(['I', 'F']) || word.len() < 4 || !word.is_char_boundary(3) {
        return word.to_ascii_lowercase();
    }

    let mut out = format!("{}.", word[..3].to_ascii_lowercase());
    for (i, c) in word[3..].chars().enumerate() {
        if c.is_ascii_uppercase() && i > 0 {
            out.push('_');
        }

        out.push(c.to_ascii_lowercase());
    }

    out
}

fn name(operator: &Operator) -> String {
    dotted(&format!("{operator:?}"))
}

fn emit_name(instruction: &Emit) -> String {
    dotted(&format!("{instruction:?}"))
}

/// The sums that compute an address: their result is what a load or store reads or writes at, or the stack pointer,
/// directly or through a local variable.
fn addresses(module: &Module, instructions: &[Instruction]) -> HashSet<usize> {
    let mut marked: HashSet<usize> = HashSet::new();
    let mut locals: HashSet<u32> = HashSet::new();
    let mut definitions: Vec<(u32, usize)> = Vec::new();
    let mut stack: Vec<Option<usize>> = Vec::new();
    for (i, instruction) in instructions.iter().enumerate() {
        let Some((pops, pushes)) = module.arity(&instruction.operator) else {
            stack.clear();
            continue;
        };
        let missing = (pops as usize).saturating_sub(stack.len());
        let mut taken = vec![None; missing];
        taken.extend(stack.split_off(stack.len() - (pops as usize - missing)));
        match &instruction.operator {
            Operator::LocalSet { local_index } | Operator::LocalTee { local_index } => {
                if let Some(producer) = taken[0] {
                    definitions.push((*local_index, producer));
                }
            }
            Operator::GlobalSet { .. } => marked.extend(taken[0]),
            other if reads_or_writes(other) => marked.extend(taken[0]),
            _ => {}
        }

        stack.extend(std::iter::repeat_n(Some(i), pushes as usize));
    }

    loop {
        let before = locals.len();
        for i in &marked {
            if let Operator::LocalGet { local_index } | Operator::LocalTee { local_index } = instructions[*i].operator {
                locals.insert(local_index);
            }
        }

        marked.extend(definitions.iter().filter(|(local, _)| locals.contains(local)).map(|(_, producer)| *producer));
        let more = marked.iter().any(|i| matches!(instructions[*i].operator, Operator::LocalGet { local_index } | Operator::LocalTee { local_index } if !locals.contains(&local_index)));
        if locals.len() == before && !more {
            return marked;
        }
    }
}

fn reads_or_writes(operator: &Operator) -> bool {
    use Operator::*;
    matches!(
        operator,
        I32Load { .. }
            | I64Load { .. }
            | F32Load { .. }
            | F64Load { .. }
            | I32Load8S { .. }
            | I32Load8U { .. }
            | I32Load16S { .. }
            | I32Load16U { .. }
            | I64Load8S { .. }
            | I64Load8U { .. }
            | I64Load16S { .. }
            | I64Load16U { .. }
            | I64Load32S { .. }
            | I64Load32U { .. }
            | I32Store { .. }
            | I64Store { .. }
            | F32Store { .. }
            | F64Store { .. }
            | I32Store8 { .. }
            | I32Store16 { .. }
            | I64Store8 { .. }
            | I64Store16 { .. }
            | I64Store32 { .. }
            | V128Load { .. }
            | V128Store { .. }
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn instructions_are_named_as_in_the_text_format() {
        assert_eq!(name(&Operator::I32LtS), "i32.lt_s");
        assert_eq!(name(&Operator::F64Neg), "f64.neg");
        assert_eq!(name(&Operator::I64Const { value: 5 }), "i64.const");
        assert_eq!(emit_name(&Emit::I32DivS), "i32.div_s");
    }

    #[test]
    fn files_outside_the_project_and_its_tests_are_left_out() {
        let files = Files::new(Path::new("/p"), &["!src/gen/**".to_string()]).unwrap();
        assert_eq!(files.relative(Path::new("/p/src/a.rs")).as_deref(), Some("src/a.rs"));
        assert_eq!(files.relative(Path::new("src/a.rs")).as_deref(), Some("src/a.rs"));
        for other in ["/q/src/a.rs", "../src/a.rs", "/p/tests/a.rs", "/p/a_test.go", "/p/src/gen/a.rs", "/p/target/a.rs"] {
            assert_eq!(files.relative(Path::new(other)), None, "{other}");
        }
    }
}
