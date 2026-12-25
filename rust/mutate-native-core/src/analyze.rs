//! Finds the mutants of one or more programs built from the same sources. An instruction becomes a mutant when the debug
//! information places it in a source file of the project and the source has, at that place, an operator the instruction
//! can have been compiled from. The mutant is the operator: every instruction it was compiled to belongs to one mutant
//! and changes together.

use std::collections::{BTreeMap, BTreeSet, HashSet};

use anyhow::Result;
use mutate_debug_core::files::{Files, Sources};
use mutate_debug_core::harness::Harness;
use mutate_debug_core::mutants::{Candidate, Mutant, matches, number};
use mutate_debug_core::source::{self, Chain, Kind, Source, Token};
use serde::Serialize;

use crate::image::Image;
use crate::insn::{Class, Compared, Flow, Insn, Patch, Processor, Use, decode, text};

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

/// The functions Rust and Go call when one of their own checks fails.
const CHECKS: &[&str] =
    &["panic_bounds_check", "panic_const", "panicking::panic_misaligned", "panicking::panic_null", "slice_index", "runtime.panic"];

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
        let code = decode(self.image.processor, start, bytes);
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
        for (&(file, line, column, class), members) in &groups {
            let path = self.paths[file as usize].as_ref().unwrap();
            let source = &self.sources[path];
            // A number there that no condition compares is none of the operands' numbers.
            let chain = source.chain(line, column).filter(|c| {
                !c.from_operand || !matches!(class, Class::Integer(_)) || {
                    let conditions = self.conditions(file, source, c, &groups);
                    members.iter().any(|i| conditions.iter().any(|c| code[*c].compares == Some(*i)))
                }
            });
            if let (Some(chain), Class::Integer(value)) = (&chain, class) {
                // A number compared there belongs to the operand the comparison was compiled from.
                let conditions = self.conditions(file, source, chain, &groups);
                for i in members {
                    let condition = conditions.iter().find(|c| code[**c].compares == Some(*i));
                    let operator = condition.and_then(|c| joined(chain, &conditions, *c, &code));
                    match operator.and_then(|t| source.number_beside(&t, value)) {
                        Some(token) => {
                            found.extend(self.candidates(class, &code, *i, source, &token).into_iter().map(|(c, p)| (path.clone(), c, p)))
                        }
                        None => statistics.no_operator += 1,
                    }
                }

                continue;
            }

            if matches!(class, Class::Relational | Class::Equality)
                && let Some(chain) = chain
            {
                let conditions = self.conditions(file, source, &chain, &groups);
                for i in members {
                    let fits = |t: &Token| match class {
                        Class::Relational => t.kind == Kind::Relational,
                        _ => matches!(t.kind, Kind::Equality | Kind::Not),
                    };
                    // A stored result that is tested again is no operator of its own, see pair.
                    match joined(&chain, &conditions, *i, &code).filter(|t| fits(t) && !code[*i].is_of_bool(&code)) {
                        Some(token) => {
                            found.extend(self.candidates(class, &code, *i, source, &token).into_iter().map(|(c, p)| (path.clone(), c, p)))
                        }
                        None => statistics.no_operator += 1,
                    }
                }

                continue;
            }

            let mut expression = source.expression(line, column);
            // What starts before an && does not reach behind it.
            if column > 0
                && let Some(joint) = expression.iter().position(|t| matches!(source.text_of(t), "&&" | "||"))
            {
                expression.truncate(joint);
            }

            // A place at an operator between two operands is that operator's own: the additions a compiler makes of x * 10
            // are not the + behind it.
            if column > 0 && !matches!(class, Class::Integer(_) | Class::Call(_)) && expression.first().is_some_and(|t| is_binary(t.kind)) {
                expression.truncate(1);
            }

            let (mut tokens, mut members) = self.pair(class, members.clone(), &code, source, &expression);
            // gcc places a condition at the bracket around it, or at the if.
            if tokens.is_empty() && matches!(class, Class::Relational | Class::Equality) {
                (tokens, members) = self.pair(class, members, &code, source, &source.condition(line, column));
            }

            // With only a line, its operators and instructions have to be told apart by their order.
            if column == 0 && !matches!(class, Class::Call(_)) {
                members.retain(|i| !self.is_check(&code, *i));
                if !matches!(class, Class::Integer(_)) {
                    let inverted =
                        code.iter().any(|c| c.inverts && self.image.debug.row(c.address).is_some_and(|r| (r.file, r.line) == (file, line)));
                    tokens = source
                        .computed(&expression)
                        .into_iter()
                        .filter(|t| {
                            tokens.iter().any(|o| o.start == t.start) || (class == Class::Equality && t.kind == Kind::Not && !inverted)
                        })
                        .collect();
                }

                // The order in which C and C++ compute a call's arguments is up to the compiler.
                let is_unordered =
                    tokens.len() > 1 && matches!(class, Class::Integer(_)) && !matches!(path.rsplit('.').next(), Some("rs" | "go" | "zig"));
                if is_unordered || !self.is_in_order(&tokens, members.len(), source, &expression) {
                    // Changing other copies of the line alone would be no change of the source.
                    for (token, i) in tokens.iter().zip(members.iter().cycle()) {
                        found.extend(self.candidates(class, &code, *i, source, token).into_iter().map(|(c, _)| (path.clone(), c, None)));
                    }

                    tokens.clear();
                }
            }

            if tokens.is_empty() {
                statistics.no_operator += if matches!(class, Class::Call(_)) { 0 } else { members.len() };
                continue;
            }

            // A bounds, overflow or zero check compares before the code's own comparison does.
            let checks = if column > 0 && matches!(class, Class::Relational | Class::Equality) && panics.contains(&(file, line, column)) {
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

    /// A line's operators of one kind, in the order they are computed in, can be matched with as many instructions.
    fn is_in_order(&self, tokens: &[Token], instructions: usize, source: &Source, line: &[Token]) -> bool {
        if tokens.is_empty() || instructions == 0 {
            return true;
        }

        // Compilers put the head of a loop before or after what it repeats.
        if let Some(head) = source.loop_head(line)
            && tokens.iter().any(|t| head.contains(&t.start))
            && tokens.iter().any(|t| t.start >= head.end)
        {
            return false;
        }

        // Go also writes calls out in place, which compiles their lines again. Where && joins values that no operator
        // compares, a count tells nothing then.
        let copies = instructions / tokens.len();
        let is_joined = line.iter().any(|t| matches!(source.text_of(t), "&&" | "||"));
        copies * tokens.len() == instructions && (copies == 1 || (self.image.harness == Harness::Go && !is_joined))
    }

    /// The condition is a check of the compiler's own: one way it goes on to a function that panics for an index out of
    /// bounds, a division by zero or an overflow.
    fn is_check(&self, code: &[Insn], i: usize) -> bool {
        let Flow::Condition(target) = code[i].flow else { return false };
        let target = code.binary_search_by_key(&target, |c| c.address).ok();
        target.into_iter().chain([i + 1]).any(|start| {
            for insn in code[start..].iter().take(12) {
                if let Some(Class::Call(function)) = insn.classes.iter().find(|c| matches!(c, Class::Call(_))) {
                    let name = self.image.functions.get(function).map_or("", |n| n.as_str());
                    return CHECKS.iter().any(|check| name.contains(check)) && !name.contains("gopanic");
                }

                if insn.flow != Flow::Next {
                    return false;
                }
            }

            false
        })
    }

    /// The conditions compiled from operands joined by && and ||, in the order of the code.
    fn conditions(&self, file: u32, source: &Source, chain: &Chain, groups: &BTreeMap<(u32, u32, u32, Class), Vec<usize>>) -> Vec<usize> {
        let (first, last) = (source.place(chain.start), source.place(chain.end));
        let mut found: Vec<usize> = groups
            .range((file, first.0, first.1, Class::Additive)..(file, last.0, last.1, Class::Additive))
            .filter(|((_, line, column, class), _)| {
                // A comparison inside an operand, such as an argument, is not one of the operands.
                let inner = source
                    .expression(*line, *column)
                    .first()
                    .is_some_and(|t| is_comparison(t.kind) && !chain.operands.iter().flatten().any(|o| o.start == t.start));
                *column > 0 && matches!(class, Class::Relational | Class::Equality) && !inner
            })
            .flat_map(|(_, members)| members.iter().copied())
            .collect();
        found.sort_unstable();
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
                let own = |i: &usize| match code[*i].step {
                    Some(v) => named || written(v),
                    None => !(adds_only && code[*i].subtracts),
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
                let of_bool = |i: &usize| code[*i].is_of_bool(code);
                return match of(&[Kind::Equality]) {
                    equal if equal.is_empty() => {
                        let file = members.first().and_then(|i| self.image.debug.row(code[*i].address)).map(|r| r.file);
                        // gcc places the inversion at the `!` and the condition that tests the result at the `if`.
                        let inverted = code.iter().filter(|c| c.inverts && c.classes.contains(&Class::BitXor)).any(|c| {
                            self.image.debug.row(c.address).filter(|r| Some(r.file) == file).is_some_and(|r| {
                                let at = source.expression(r.line, r.column);
                                at.iter().any(|t| t.kind == Kind::Not && expression.iter().any(|o| o.start == t.start))
                            })
                        });
                        // Without the `!` of a bool the value is as it was before: whatever made it a bool stays.
                        (of(&[Kind::Not]), if inverted { Vec::new() } else { members })
                    }
                    equal => (equal, members.into_iter().filter(|i| !of_bool(i)).collect()),
                };
            }
            Class::BitXor => match of(&[Kind::BitXor]) {
                xor if xor.is_empty() => return (of(&[Kind::Not]), members.into_iter().filter(|i| code[*i].inverts).collect()),
                xor => xor,
            },
            Class::Integer(value) => {
                let masks = !of(&[Kind::BitAnd]).is_empty();
                // Arm64 loads the 10 of x % 10 for a product, also when the division itself is done without one.
                let line = |i: &Insn| self.image.debug.row(i.address).map(|r| (r.file, r.line));
                let here = members.first().and_then(|i| line(&code[*i]));
                let divides =
                    self.image.processor != Processor::Arm64 || code.iter().any(|c| c.classes.contains(&Class::Divide) && line(c) == here);
                // What a number was compiled to depends on the operators beside it.
                let fits = |m: &usize, i: usize| {
                    let before = i.checked_sub(1).map(|i| expression[i].kind);
                    let is_comparison = |kind| matches!(kind, Some(Kind::Relational | Kind::Equality));
                    match code[*m].uses {
                        // A comparison holds its number, and a mov makes the comparison's own result.
                        Use::Compares => is_comparison(before) || is_comparison(expression.get(i + 1).map(|t| t.kind)),
                        Use::Loads => !is_comparison(before) && (divides || !matches!(before, Some(Kind::Divide | Kind::Remainder))),
                        // The product in a remainder and the mask in x % 2 == 1 are not the source's.
                        Use::Multiplies => !matches!(before, Some(Kind::Divide | Kind::Remainder)),
                        Use::Masks => masks,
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
                    // A sum, though, never loads the opposite of its number.
                    let of_sum = |m: &usize| !(subtracted && value < 0) || code[*m].classes.contains(&Class::Additive);
                    if literal.is_some_and(|v| (v == value as i128 && (!negative || subtracted)) || (negative && -v == value as i128))
                        && members.iter().any(|m| fits(m, i) && of_sum(m))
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
        let operator = source.text_of(token);
        let mut found = Vec::new();
        let mut add = |mutator, replacement: String, patch: Option<Patch>| {
            let description = patch.as_ref().map_or(String::new(), |patch| {
                let old = code.iter().find(|c| c.address == patch.address).map_or(&insn.bytes, |c| &c.bytes);
                format!("{} to {}", text(self.image.processor, patch.address, old), text(self.image.processor, patch.address, &patch.bytes))
            });
            found.push((
                Candidate { mutator, token_start: token.start, token_end: token.end, replacement_text: replacement, description },
                patch,
            ));
        };
        match class {
            Class::Additive if operator.contains('+') => add("native.arith.add-to-sub", operator.replace('+', "-"), insn.swap_additive()),
            Class::Additive => add("native.arith.sub-to-add", operator.replace('-', "+"), insn.swap_additive()),
            Class::Multiply => match insn.change_multiply() {
                Some((true, patch)) => add("native.arith.mul-to-div", operator.replace('*', "/"), Some(patch)),
                Some((false, patch)) => add("native.arith.mul-to-add", operator.replace('*', "+"), Some(patch)),
                None => add("native.arith.mul-to-add", operator.replace('*', "+"), None),
            },
            Class::Divide if token.kind == Kind::Remainder => {}
            Class::Divide => add("native.arith.div-to-mul", operator.replace('/', "*"), insn.change_divide()),
            Class::BitAnd => add("native.bitwise.and-to-or", operator.replace('&', "|"), insn.change_bitwise()),
            Class::BitOr => add("native.bitwise.or-to-and", operator.replace('|', "&"), insn.change_bitwise()),
            Class::BitXor if token.kind == Kind::Not => add("native.unary.not-removal", String::new(), insn.remove()),
            Class::BitXor => add("native.bitwise.xor-to-and", operator.replace('^', "&"), insn.change_bitwise()),
            Class::ShiftLeft => add("native.bitwise.shl-to-shr", operator.replace('<', ">"), insn.change_shift()),
            Class::ShiftRight => add("native.bitwise.shr-to-shl", operator.replace('>', "<"), insn.change_shift()),
            Class::Negate => add("native.unary.negate-removal", String::new(), insn.remove()),
            Class::Equality => {
                let (id, new) = match operator {
                    "==" => ("native.compare.eq-to-ne", "!="),
                    "!=" => ("native.compare.ne-to-eq", "=="),
                    _ => ("native.unary.not-removal", ""),
                };
                add(id, new.to_string(), insn.negate_condition());
            }
            Class::Relational => {
                let (boundary_id, boundary, negated_id, negated) = match operator {
                    "<" => ("native.compare.lt-to-le", "<=", "native.compare.lt-to-ge", ">="),
                    "<=" => ("native.compare.le-to-lt", "<", "native.compare.le-to-gt", ">"),
                    ">" => ("native.compare.gt-to-ge", ">=", "native.compare.gt-to-le", "<="),
                    _ => ("native.compare.ge-to-gt", ">", "native.compare.ge-to-lt", "<"),
                };
                add(boundary_id, boundary.to_string(), boundary_patch(code, i, source, token));
                add(negated_id, negated.to_string(), insn.reverse_order(code));
            }
            Class::Integer(_) if token.kind == Kind::True => {
                add("native.boolean.true-to-false", "false".to_string(), insn.set_immediate(0))
            }
            Class::Integer(_) if token.kind == Kind::False => {
                add("native.boolean.false-to-true", "true".to_string(), insn.set_immediate(1))
            }
            // The other constants come from instructions that hold them; a register is cleared as a whole.
            Class::Integer(value) => {
                let literal = source::integer(operator).unwrap_or(0);
                let new = if literal == value as i128 { value.checked_add(1) } else { value.checked_sub(1) };
                let new = new.filter(|_| insn.immediate.is_some());
                add("native.number.increment", (literal + 1).to_string(), new.and_then(|n| insn.set_immediate(n)));
            }
            Class::Call(_) => {
                let end = source.call_end(token).unwrap_or(token.end);
                found.push((
                    Candidate {
                        mutator: "native.call.remove-void",
                        token_start: token.start,
                        token_end: end,
                        replacement_text: String::new(),
                        description: format!("call {operator} removed"),
                    },
                    insn.remove(),
                ));
            }
        }

        found
    }
}

fn is_binary(kind: Kind) -> bool {
    matches!(
        kind,
        Kind::Additive
            | Kind::Multiply
            | Kind::Divide
            | Kind::Remainder
            | Kind::BitAnd
            | Kind::BitOr
            | Kind::BitXor
            | Kind::ShiftLeft
            | Kind::ShiftRight
    ) || is_comparison(kind)
}

fn is_comparison(kind: Kind) -> bool {
    matches!(kind, Kind::Relational | Kind::Equality)
}

/// The comparison a condition placed at an `&&` or `||` comes from. clang places the condition of the operand before it
/// there, gcc also that of the one behind it or of another; both compile the operands in their order.
fn joined(chain: &Chain, conditions: &[usize], i: usize, code: &[Insn]) -> Option<Token> {
    let of_values: Vec<usize> = conditions.iter().filter(|i| !code[**i].is_of_bool(code)).copied().collect();
    let aligned = [conditions, &of_values].into_iter().find(|c| c.len() == chain.operands.len())?;
    chain.operands[aligned.iter().position(|c| *c == i)?]
}

/// A comparison with the case that both are equal on the other side. Compilers write `x < 5` as `x <= 4` too: then the
/// condition says one thing and the source another, and it is the constant that has to change.
fn boundary_patch(code: &[Insn], i: usize, source: &Source, token: &Token) -> Option<Patch> {
    let order = code[i].order()?;
    let compare = &code[code[i].compares?];
    let compared = compare.compared();
    let constant = match compared {
        Compared::Zero => 0,
        Compared::Constant(value) => value,
        // The sign of a difference is no order, since it can overflow. Arm64 has it for `<` of floating-point numbers too.
        Compared::Value if order.is_sign => return None,
        Compared::Value | Compared::Float => return code[i].move_boundary(),
    };
    let at = source.tokens.partition_point(|t| t.start < token.start);
    let literal = |t: Option<&Token>| t.is_some_and(|t| t.kind == Kind::Number);
    // A constant is on the right in machine code, and nearly always in the source.
    let on_left = at > 0 && literal(source.tokens.get(at - 1)) && !literal(source.tokens.get(at + 1));
    let expected = match source.text_of(token) {
        "<" | ">=" => !on_left,
        _ => on_left,
    };
    if order.excludes_equal == expected {
        // Without an overflow a sign is an order: js becomes jle, jns becomes jg.
        return match order.is_sign {
            true if constant == 0 => code[i].sign_to_order(),
            true => None,
            false => code[i].move_boundary(),
        };
    }

    // Another condition may read the same comparison, and a sign goes only with 0.
    let shared = code.iter().filter(|c| c.compares == code[i].compares).count() > 1;
    if compared == Compared::Zero || order.is_sign || shared {
        return None;
    }

    compare.set_immediate(if order.excludes_equal { constant.checked_sub(1)? } else { constant.checked_add(1)? })
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::path::Path;

    /// The operators with a mutant in a program of tests/programs, as line:column, without the numbers.
    fn mutants(program: &str) -> Vec<(String, String)> {
        let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/programs");
        let mut image = Image::read(&root.join(program)).unwrap();
        // clang writes full paths for Windows and macOS.
        image.debug.files = image.debug.files.iter().map(|f| root.join(f.file_name().unwrap())).collect();
        let files = Files::new(&mutate_debug_core::debug::normalize(&root), &[]).unwrap();
        let analysis = analyze(&[image], &files, &["native.number.*".to_string()]).unwrap();
        assert!(analysis.mutants.iter().all(|m| m.instructions == 1), "{program}: an operator took the instructions of another");
        analysis
            .mutants
            .iter()
            .map(|m| {
                (
                    format!("{}:{} {} {}", m.location.start_line, m.location.start_column, m.original_text, m.replacement_text),
                    m.description.clone(),
                )
            })
            .collect()
    }

    #[test]
    fn every_compiler_gives_joined_comparisons_their_own_mutants() {
        for program in ["gcc-x64", "clang-x64", "gcc-arm64", "clang-arm64", "windows-x64.exe", "macos-arm64"] {
            let mutants = mutants(program);
            let shown: Vec<&str> = mutants.iter().map(|(m, _)| m.as_str()).filter(|m| !m.contains('*')).collect();
            let expected = [
                "2:41 > >=",
                "2:41 > <=",
                "2:50 < >=",
                "2:50 < <=",
                "2:59 != ==",
                "3:41 > >=",
                "3:41 > <=",
                "3:50 < >=",
                "3:50 < <=",
                "3:57 ! ",
                "5:12 >= >",
                "5:12 >= <",
                "5:28 <= >",
                "5:28 <= <",
                "9:14 < >=",
                "9:14 < <=",
                "11:43 + -",
                "12:43 < >=",
                "12:43 < <=",
                "14:11 >= >",
                "14:11 >= <",
                "14:23 <= >",
                "14:23 <= <",
                "21:9 ! ",
            ];
            assert_eq!(shown, expected, "{program}");

            // The first condition of a line is the one of its first operand.
            let first = |line: &str| mutants.iter().find(|(m, _)| m.starts_with(line)).unwrap().1.clone();
            let (all, any) = if program.contains("x64") { ("jle", "jg") } else { ("b.le", "b.gt") };
            assert!(first("2:41").starts_with(all) && first("3:41").starts_with(any), "{program}: {} {}", first("2:41"), first("3:41"));
        }
    }
}
