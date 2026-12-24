//! Finds the mutants of one or more programs built from the same sources. An instruction becomes a mutant when the debug
//! information places it in a source file of the project and the source has, at that place, an operator the instruction
//! can have been compiled from. The mutant is the operator: every instruction it was compiled to belongs to one mutant
//! and changes together.

use std::collections::{BTreeMap, BTreeSet, HashSet};

use anyhow::Result;
use iced_x86::{ConditionCode, Mnemonic, OpKind};
use mutate_debug_core::files::{Files, Sources};
use mutate_debug_core::mutants::{Candidate, Mutant, matches, number};
use mutate_debug_core::source::{self, Kind, Source, Token};
use serde::Serialize;

use crate::image::Image;
use crate::x64::{self, Class, Insn, Patch};

/// Counts of the instructions looked at, to show how much the compiler added.
#[derive(Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Statistics {
    /// Instructions of the project's functions that an operator can have been compiled to.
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
    /// Per program, the changes of every mutant.
    pub patches: Vec<BTreeMap<u32, Vec<Patch>>>,
    pub warnings: Vec<String>,
    pub statistics: Statistics,
}

/// The patch is missing when the instruction has no room for the change.
type Found = (String, Candidate, Option<Patch>);

pub fn analyze(images: &[Image], files: &Files, exclude_mutators: &[String]) -> Result<Analysis> {
    let mut analysis = Analysis::default();
    let mut sources = Sources::default();
    let mut found = Vec::new();
    let mut incomplete = HashSet::new();
    let mut overflow_checks = false;
    for (i, image) in images.iter().enumerate() {
        let paths: Vec<Option<String>> = image.debug.files.iter().map(|f| files.relative(f)).collect();
        sources.load(files, &paths);
        overflow_checks |= image.functions.values().any(|n| n.contains("panic_const_add_overflow"));
        let program = Program { image, paths: &paths, sources: &sources };
        for (start, end) in program.functions() {
            for (path, candidate, patch) in program.function(start, end, &mut analysis.statistics) {
                if !exclude_mutators.iter().any(|p| matches(p, candidate.mutator)) {
                    match patch {
                        Some(patch) => found.push((path, candidate, (i, patch))),
                        None => {
                            incomplete.insert((path, candidate.token_start, candidate.mutator));
                        }
                    }
                }
            }
        }
    }

    // With one instruction changed and another not, the program would do what no change of the source does.
    found.retain(|(path, candidate, _)| !incomplete.contains(&(path.clone(), candidate.token_start, candidate.mutator)));
    if sources.is_empty() {
        analysis.warnings.push(
            "No debug information points to a source file of the project, so no instruction can be placed in it. Build with debug information (cargo: a profile with debug = true; clang and gcc: -g; not stripped)."
                .to_string(),
        );
    }

    if overflow_checks {
        analysis.warnings.push(
            "The program checks for integer overflow, so a mutated sum can panic where a release build would go on. Build it with -C overflow-checks=off to test what ships.".to_string(),
        );
    }

    analysis.patches = images.iter().map(|_| BTreeMap::new()).collect();
    for (mutant, placements) in number(found, &sources) {
        analysis.statistics.placed += mutant.instructions;
        for (i, patch) in placements {
            analysis.patches[i].entry(mutant.id).or_insert_with(Vec::new).push(patch);
        }

        analysis.mutants.push(mutant);
    }

    analysis.files = sources.names();
    Ok(analysis)
}

struct Program<'a> {
    image: &'a Image,
    paths: &'a [Option<String>],
    sources: &'a Sources,
}

impl Program<'_> {
    /// Where the functions with code of the project start and end.
    fn functions(&self) -> Vec<(u64, u64)> {
        let starts: BTreeSet<u64> = self.image.functions.keys().chain(self.image.debug.subprograms.keys()).copied().collect();
        let mut found = BTreeSet::new();
        for row in self.image.debug.rows.iter().filter(|r| self.paths[r.file as usize].is_some()) {
            let start = starts.range(..=row.start).next_back().copied().unwrap_or(row.start);
            let end = starts.range(row.start + 1..).next().copied().unwrap_or(u64::MAX);
            let section = self.image.code.iter().find(|c| c.address <= row.start && row.start < c.address + c.bytes.len() as u64);
            if let Some(section) = section {
                found.insert((start.max(section.address), end.min(section.address + section.bytes.len() as u64)));
            }
        }

        found.into_iter().collect()
    }

    fn function(&self, start: u64, end: u64, statistics: &mut Statistics) -> Vec<Found> {
        let Some(bytes) = self.image.bytes(start, end) else { return Vec::new() };
        let code = x64::decode(start, bytes);
        // The instructions that can come from one place and one kind of operator, in the order of the code.
        let mut groups: BTreeMap<(u32, u32, u32, Class), Vec<usize>> = BTreeMap::new();
        let mut panics = HashSet::new();
        for (i, insn) in code.iter().enumerate() {
            let Some(row) = self.image.debug.row(insn.address) else { continue };
            let Some(source) = self.paths[row.file as usize].as_ref().and_then(|p| self.sources.get(p)) else { continue };
            let place = (row.file, row.line, row.column);
            if source.expression(row.line, 0).first().is_some_and(|t| source.is_test(t.start)) {
                continue;
            }

            for class in &insn.classes {
                if let Class::Call(target) = class {
                    if self.image.functions.get(target).is_some_and(|n| n.contains("panic")) {
                        panics.insert(place);
                    }
                } else {
                    statistics.candidates += 1;
                    if insn.is_address {
                        statistics.addresses += 1;
                        continue;
                    }
                }

                groups.entry((place.0, place.1, place.2, *class)).or_default().push(i);
            }
        }

        let mut found = Vec::new();
        for ((file, line, column, class), members) in groups {
            let path = self.paths[file as usize].as_ref().unwrap();
            let source = &self.sources[path];
            let expression = source.expression(line, column);
            let (mut tokens, mut members) = self.pair(class, members.clone(), &code, source, &expression);
            // gcc places a condition at the bracket around it, or at the if.
            if tokens.is_empty() && matches!(class, Class::Relational | Class::Equality) {
                (tokens, members) = self.pair(class, members, &code, source, &source.condition(line, column));
            }

            if tokens.is_empty() {
                statistics.no_operator += if matches!(class, Class::Call(_)) { 0 } else { members.len() };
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
                let token = &tokens[n % tokens.len()];
                found.extend(self.candidates(class, &code, *i, source, token).into_iter().map(|(c, p)| (path.clone(), c, p)));
            }
        }

        found
    }

    /// The operators a place's instructions of one class can come from, and those instructions.
    fn pair(&self, class: Class, members: Vec<usize>, code: &[Insn], source: &Source, expression: &[Token]) -> (Vec<Token>, Vec<usize>) {
        let of = |kinds: &[Kind]| expression.iter().filter(|t| kinds.contains(&t.kind)).copied().collect::<Vec<_>>();
        let tokens = match class {
            Class::Additive => {
                let tokens = of(&[Kind::Additive]);
                let adds_only = tokens.iter().all(|t| source.text_of(t).starts_with('+'));
                let written = |v: i64| {
                    let numbers = expression.iter().filter(|t| t.kind == Kind::Number);
                    numbers.filter_map(|t| source::integer(source.text_of(t))).any(|n| n == v.unsigned_abs() as i128)
                };
                // The constants of all these languages start with a capital, and ++ has none.
                let named = tokens.iter().any(|t| matches!(source.text_of(t), "++" | "--"))
                    || expression.iter().any(|t| t.kind == Kind::Name && source.text_of(t).starts_with(char::is_uppercase));
                // An optimizer walks through an array beside the sum: by a step the source does not have, or by a
                // difference where the source only adds.
                let own = |i: &usize| match step(&code[*i]) {
                    Some(v) => named || written(v),
                    None => !(adds_only && code[*i].instruction.mnemonic() == Mnemonic::Sub),
                };
                return (tokens, members.into_iter().filter(own).collect());
            }
            Class::Multiply => of(&[Kind::Multiply]),
            // The remainder comes from the same instruction, and has no mutant.
            Class::Divide => of(&[Kind::Divide, Kind::Remainder]),
            Class::BitAnd => of(&[Kind::BitAnd]),
            Class::BitOr => of(&[Kind::BitOr]),
            Class::ShiftLeft => of(&[Kind::ShiftLeft]),
            Class::ShiftRight => of(&[Kind::ShiftRight]),
            Class::Relational => of(&[Kind::Relational]),
            Class::Negate => of(&[Kind::Negate]),
            Class::Equality => {
                // A comparison's result is often stored as a bool and tested again: that is the same operator, and changing
                // both would change nothing.
                let of_bool = |i: &usize| code[*i].compares.is_some_and(|c| tests_bool(&code[c]));
                return match of(&[Kind::Equality]) {
                    equal if equal.is_empty() => {
                        let place = members.first().and_then(|i| self.image.debug.row(code[*i].address));
                        let inverted = code.iter().any(|c| {
                            c.classes.contains(&Class::BitXor)
                                && inverts(c)
                                && self.image.debug.row(c.address).map(|r| (r.file, r.line, r.column))
                                    == place.map(|r| (r.file, r.line, r.column))
                        });
                        (of(&[Kind::Not]), members.into_iter().filter(|i| !inverted || !of_bool(i)).collect())
                    }
                    equal => (equal, members.into_iter().filter(|i| !of_bool(i)).collect()),
                };
            }
            Class::BitXor => match of(&[Kind::BitXor]) {
                xor if xor.is_empty() => return (of(&[Kind::Not]), members.into_iter().filter(|i| inverts(&code[*i])).collect()),
                xor => xor,
            },
            Class::Integer(value) => {
                let masks = !of(&[Kind::BitAnd]).is_empty();
                // What a number was compiled to depends on the operators beside it.
                let fits = |m: &usize, i: usize| {
                    let before = i.checked_sub(1).map(|i| expression[i].kind);
                    let is_comparison = |kind| matches!(kind, Some(Kind::Relational | Kind::Equality));
                    match code[*m].instruction.mnemonic() {
                        // A comparison holds its number, and a mov makes the comparison's own result.
                        Mnemonic::Cmp => is_comparison(before) || is_comparison(expression.get(i + 1).map(|t| t.kind)),
                        Mnemonic::Mov | Mnemonic::Xor => !is_comparison(before),
                        // The product in a remainder and the mask in x % 2 == 1 are not the source's.
                        Mnemonic::Imul => !matches!(before, Some(Kind::Divide | Kind::Remainder)),
                        Mnemonic::And => masks,
                        _ => true,
                    }
                };
                let (mut literals, mut places) = (Vec::new(), Vec::new());
                for (i, token) in expression.iter().enumerate() {
                    let before = i.checked_sub(1).map(|i| &expression[i]);
                    let negative = before.is_some_and(|b| b.kind == Kind::Negate || b.kind == Kind::Additive && source.text_of(b) == "-");
                    let subtracted = before.is_some_and(|b| b.kind == Kind::Additive);
                    let literal = match token.kind {
                        Kind::Number => source::integer(source.text_of(token)),
                        Kind::True => Some(1),
                        Kind::False => Some(0),
                        _ => None,
                    };
                    // x - 5 is compiled as it is or as x + -5.
                    if literal.is_some_and(|v| (v == value as i128 && (!negative || subtracted)) || (negative && -v == value as i128))
                        && members.iter().any(|m| fits(m, i))
                    {
                        places.push(i);
                        literals.push(*token);
                    }
                }

                let members = members.into_iter().filter(|m| places.iter().any(|i| fits(m, *i))).collect();
                return (literals, members);
            }
            Class::Call(target) => match self.void_function(target) {
                Some(name) => expression
                    .iter()
                    .filter(|t| t.kind == Kind::Name && source.text_of(t) == name && source.call_end(t).is_some())
                    .copied()
                    .collect(),
                None => Vec::new(),
            },
        };
        (tokens, members)
    }

    /// The name of a function of the project that returns nothing, by its declaration: a function that returns a struct
    /// writes it through a pointer.
    fn void_function(&self, start: u64) -> Option<&str> {
        let row = self.image.debug.row(start)?;
        self.paths[row.file as usize].as_ref()?;
        let program = self.image.debug.subprograms.get(&start)?;
        (!program.returns_value).then(|| program.name.split('<').next().unwrap_or(""))
    }

    fn candidates(&self, class: Class, code: &[Insn], i: usize, source: &Source, token: &Token) -> Vec<(Candidate, Option<Patch>)> {
        let insn = &code[i];
        let text = source.text_of(token);
        let mut found = Vec::new();
        let mut add = |mutator, replacement: String, patch: Option<Patch>| {
            let description = patch.as_ref().map_or(String::new(), |patch| {
                let old = code.iter().find(|c| c.address == patch.address).map_or(&insn.bytes, |c| &c.bytes);
                format!("{} to {}", x64::text(patch.address, old), x64::text(patch.address, &patch.bytes))
            });
            found.push((
                Candidate { mutator, token_start: token.start, token_end: token.end, replacement_text: replacement, description },
                patch,
            ));
        };
        match class {
            Class::Additive if text.contains('+') => add("native.arith.add-to-sub", text.replace('+', "-"), x64::swap_additive(insn)),
            Class::Additive => add("native.arith.sub-to-add", text.replace('-', "+"), x64::swap_additive(insn)),
            Class::Multiply => match x64::change_multiply(insn) {
                Some((true, patch)) => add("native.arith.mul-to-div", text.replace('*', "/"), Some(patch)),
                Some((false, patch)) => add("native.arith.mul-to-add", text.replace('*', "+"), Some(patch)),
                None => add("native.arith.mul-to-add", text.replace('*', "+"), None),
            },
            Class::Divide if token.kind == Kind::Remainder => {}
            Class::Divide => add("native.arith.div-to-mul", text.replace('/', "*"), Some(x64::change_divide(insn))),
            Class::BitAnd => add("native.bitwise.and-to-or", text.replace('&', "|"), x64::change_bitwise(insn)),
            Class::BitOr => add("native.bitwise.or-to-and", text.replace('|', "&"), x64::change_bitwise(insn)),
            Class::BitXor if token.kind == Kind::Not => add("native.unary.not-removal", String::new(), Some(x64::remove(insn))),
            Class::BitXor => add("native.bitwise.xor-to-and", text.replace('^', "&"), x64::change_bitwise(insn)),
            Class::ShiftLeft => add("native.bitwise.shl-to-shr", text.replace('<', ">"), x64::change_shift(insn)),
            Class::ShiftRight => add("native.bitwise.shr-to-shl", text.replace('>', "<"), x64::change_shift(insn)),
            Class::Negate => add("native.unary.negate-removal", String::new(), Some(x64::remove(insn))),
            Class::Equality => {
                let (id, new) = match text {
                    "==" => ("native.compare.eq-to-ne", "!="),
                    "!=" => ("native.compare.ne-to-eq", "=="),
                    _ => ("native.unary.not-removal", ""),
                };
                add(id, new.to_string(), Some(x64::negate_condition(insn)));
            }
            Class::Relational => {
                let (boundary_id, boundary, negated_id, negated) = match text {
                    "<" => ("native.compare.lt-to-le", "<=", "native.compare.lt-to-ge", ">="),
                    "<=" => ("native.compare.le-to-lt", "<", "native.compare.le-to-gt", ">"),
                    ">" => ("native.compare.gt-to-ge", ">=", "native.compare.gt-to-le", "<="),
                    _ => ("native.compare.ge-to-gt", ">", "native.compare.ge-to-lt", "<"),
                };
                add(boundary_id, boundary.to_string(), boundary_patch(code, i, source, token));
                add(negated_id, negated.to_string(), Some(x64::negate_condition(insn)));
            }
            Class::Integer(_) if token.kind == Kind::True => {
                add("native.boolean.true-to-false", "false".to_string(), x64::set_immediate(insn, 0))
            }
            Class::Integer(_) if token.kind == Kind::False => {
                add("native.boolean.false-to-true", "true".to_string(), x64::set_immediate(insn, 1))
            }
            // The other constants come from instructions that hold them; a register is cleared as a whole.
            Class::Integer(value) => {
                let literal = source::integer(text).unwrap_or(0);
                let new = if literal == value as i128 { value.checked_add(1) } else { value.checked_sub(1) };
                let new = new.filter(|_| x64::immediate(&insn.instruction).is_some());
                add("native.number.increment", (literal + 1).to_string(), new.and_then(|n| x64::set_immediate(insn, n)));
            }
            Class::Call(_) => {
                let end = source.call_end(token).unwrap_or(token.end);
                found.push((
                    Candidate {
                        mutator: "native.call.remove-void",
                        token_start: token.start,
                        token_end: end,
                        replacement_text: String::new(),
                        description: format!("call {text} removed"),
                    },
                    Some(x64::remove(insn)),
                ));
            }
        }

        found
    }
}

/// The constant an instruction adds or subtracts.
fn step(insn: &Insn) -> Option<i64> {
    match insn.instruction.mnemonic() {
        Mnemonic::Inc | Mnemonic::Dec => Some(1),
        Mnemonic::Lea => Some(insn.instruction.memory_displacement64() as i64),
        _ => x64::immediate(&insn.instruction),
    }
}

/// `test $1, %al`: the value is a bool, which mostly a comparison made.
fn tests_bool(insn: &Insn) -> bool {
    insn.instruction.mnemonic() == Mnemonic::Test && insn.instruction.op1_kind() == OpKind::Immediate8 && insn.instruction.immediate8() == 1
}

/// `!x` on a bool.
fn inverts(insn: &Insn) -> bool {
    insn.instruction.mnemonic() == Mnemonic::Xor && matches!(x64::immediate(&insn.instruction), Some(1 | -1))
}

/// A comparison with the case that both are equal on the other side. Compilers write `x < 5` as `x <= 4` too: then the
/// condition says one thing and the source another, and it is the constant that has to change.
fn boundary_patch(code: &[Insn], i: usize, source: &Source, token: &Token) -> Option<Patch> {
    use ConditionCode::{ae, b, ge, l, ns, s};
    let condition = code[i].instruction.condition_code();
    let compare = &code[code[i].compares?];
    let constant = match compare.instruction.mnemonic() {
        Mnemonic::Cmp => x64::immediate(&compare.instruction),
        // Compares with 0, which is nowhere to be changed.
        Mnemonic::Test => Some(0),
        _ => None,
    };
    let is_test = compare.instruction.mnemonic() == Mnemonic::Test;
    if matches!(condition, s | ns) {
        // Without an overflow a sign is an order: js becomes jle, jns becomes jg.
        return is_test.then(|| x64::sign_to_order(&code[i]));
    }

    let Some(constant) = constant else { return x64::move_boundary(&code[i]) };
    let at = source.tokens.partition_point(|t| t.start < token.start);
    let literal = |t: Option<&Token>| t.is_some_and(|t| t.kind == Kind::Number);
    // A constant is on the right in machine code, and nearly always in the source.
    let on_left = at > 0 && literal(source.tokens.get(at - 1)) && !literal(source.tokens.get(at + 1));
    let excludes_equal = matches!(condition, l | ge | b | ae);
    let expected = match source.text_of(token) {
        "<" | ">=" => !on_left,
        _ => on_left,
    };
    if excludes_equal == expected {
        return x64::move_boundary(&code[i]);
    }

    // Another condition may read the same comparison.
    let shared = code.iter().filter(|c| c.compares == code[i].compares).count() > 1;
    if is_test || shared {
        return None;
    }

    x64::set_immediate(compare, if excludes_equal { constant.checked_sub(1)? } else { constant.checked_add(1)? })
}
