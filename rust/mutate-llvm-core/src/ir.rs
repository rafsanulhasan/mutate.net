//! Reads the text form of LLVM IR, which stays the same from version to version where the binary form does not. Only
//! what mutants need is understood: instructions on numbers, calls, and the metadata that leads back to the source.

use std::collections::HashMap;
use std::path::{Path, PathBuf};

use mutate_debug_core::debug::normalize;

pub struct Place {
    pub file: PathBuf,
    pub line: u32,
    pub column: u32,
}

/// The numbered metadata of a module, by number.
pub struct Metadata<'a> {
    nodes: HashMap<u32, &'a str>,
}

impl<'a> Metadata<'a> {
    pub fn read(text: &'a str) -> Self {
        let nodes = text
            .lines()
            .filter_map(|line| {
                let (number, node) = line.strip_prefix('!')?.split_once(" = ")?;
                Some((number.parse().ok()?, node.strip_prefix("distinct ").unwrap_or(node)))
            })
            .collect();
        Self { nodes }
    }

    fn node(&self, reference: &str) -> Option<&'a str> {
        self.nodes.get(&reference.strip_prefix('!')?.parse().ok()?).copied()
    }

    /// Where the instruction with this `!dbg` reference comes from.
    pub fn place(&self, reference: &str) -> Option<Place> {
        let location = self.node(reference)?;
        let number = |name| field(location, name).and_then(|v| v.parse().ok()).unwrap_or(0);
        let line = number("line");
        (line > 0).then_some(())?;
        Some(Place { file: self.file(field(location, "scope")?)?, line, column: number("column") })
    }

    /// The file of a scope, or of the scopes around it.
    pub fn file(&self, scope: &str) -> Option<PathBuf> {
        let mut scope = self.node(scope)?;
        for _ in 0..64 {
            if let Some(file) = field(scope, "file").and_then(|f| self.node(f)) {
                let text = |name| field(file, name).map(unescape).unwrap_or_default();
                return Some(normalize(&Path::new(&text("directory")).join(text("filename"))));
            }

            scope = self.node(field(scope, "scope")?)?;
        }

        None
    }

    /// Whether the function with this DISubprogram returns nothing.
    pub fn returns_nothing(&self, subprogram: &str) -> bool {
        let types = self.node(subprogram).and_then(|s| self.node(field(s, "type")?)).and_then(|t| self.node(field(t, "types")?));
        types.is_some_and(|types| types.starts_with("!{null"))
    }
}

/// The value of a field of a specialized metadata node: `line` of `!DILocation(line: 5, scope: !3)`.
fn field<'a>(node: &'a str, name: &str) -> Option<&'a str> {
    let fields = node.split_once('(')?.1.strip_suffix(')')?;
    split(fields).into_iter().find_map(|f| f.strip_prefix(name)?.strip_prefix(": "))
}

fn unescape(quoted: &str) -> String {
    let bytes = quoted.trim_matches('"').as_bytes();
    let mut text = Vec::new();
    let mut i = 0;
    while i < bytes.len() {
        let code = (bytes[i] == b'\\').then(|| bytes.get(i + 1..i + 3)).flatten().and_then(|h| std::str::from_utf8(h).ok());
        if let Some(code) = code.and_then(|c| u8::from_str_radix(c, 16).ok()) {
            text.push(code);
            i += 3;
        } else {
            text.push(bytes[i]);
            i += 1;
        }
    }

    String::from_utf8_lossy(&text).into_owned()
}

/// Splits at the commas outside brackets and quotes.
pub fn split(text: &str) -> Vec<&str> {
    let (mut parts, mut start, mut depth, mut quoted) = (Vec::new(), 0, 0, false);
    for (i, b) in text.bytes().enumerate() {
        match b {
            b'"' => quoted = !quoted,
            _ if quoted => {}
            b'(' | b'[' | b'{' | b'<' => depth += 1,
            b')' | b']' | b'}' | b'>' => depth -= 1,
            b',' if depth == 0 => {
                parts.push(text[start..i].trim());
                start = i + 1;
            }
            _ => {}
        }
    }

    if !text[start..].trim().is_empty() {
        parts.push(text[start..].trim());
    }

    parts
}

/// The type at the start of the text, and what follows it.
pub fn split_type(text: &str) -> (&str, &str) {
    let (mut depth, mut quoted) = (0, false);
    for (i, b) in text.bytes().enumerate() {
        match b {
            b'"' => quoted = !quoted,
            _ if quoted => {}
            b'(' | b'[' | b'{' | b'<' => depth += 1,
            b')' | b']' | b'}' | b'>' => depth -= 1,
            b' ' if depth == 0 => return (&text[..i], text[i + 1..].trim_start()),
            _ => {}
        }
    }

    (text, "")
}

/// A number type that mutants can be made for.
pub fn is_integer(kind: &str) -> bool {
    kind.strip_prefix('i').is_some_and(|bits| bits.parse::<u32>().is_ok_and(|b| b <= 64))
}

pub fn is_float(kind: &str) -> bool {
    matches!(kind, "float" | "double")
}

/// `a OP b`: arithmetic, or a comparison.
#[derive(Debug, PartialEq, Clone, Copy)]
pub struct Binary<'a> {
    pub operator: &'a str,
    /// What stands between the operator and the type, such as `nsw`, or a comparison's predicate.
    pub flags: &'a str,
    pub kind: &'a str,
    pub left: &'a str,
    pub right: &'a str,
}

#[derive(Debug, PartialEq, Clone)]
pub struct Call<'a> {
    /// `call` or `invoke` with what stands before the name, the name, and what follows the arguments.
    pub before: &'a str,
    pub name: &'a str,
    pub arguments: Vec<&'a str>,
    pub after: &'a str,
    pub kind: &'a str,
}

#[derive(Debug, PartialEq, Clone)]
pub enum Operation<'a> {
    Binary(Binary<'a>),
    /// `sadd.with.overflow` and the like: the operator, whether it is signed, its type and operands.
    Overflowing(Binary<'a>, bool),
    FloatNegate(&'a str, &'a str),
    /// `store` or `ret` of one value: what it is, the type, the value, and the rest.
    Use(&'a str, &'a str, &'a str, &'a str),
    Call(Call<'a>),
}

#[derive(Debug, PartialEq, Clone)]
pub struct Instruction<'a> {
    pub result: Option<&'a str>,
    pub operation: Operation<'a>,
    /// The metadata attached to it, with the comma in front.
    pub metadata: &'a str,
    pub location: &'a str,
}

const OPERATORS: &[&str] = &[
    "add", "sub", "mul", "sdiv", "udiv", "srem", "urem", "and", "or", "xor", "shl", "lshr", "ashr", "fadd", "fsub", "fmul", "fdiv", "frem",
    "icmp", "fcmp",
];

impl<'a> Instruction<'a> {
    /// The instruction on a line, when it is one that can be changed and says where it comes from.
    pub fn read(line: &'a str) -> Option<Self> {
        let line = line.trim();
        let at = line.find(", !dbg !")?;
        // Other metadata may stand before the location.
        let tail = line[..at].find(", !").map_or(at, |i| if line[i..at].contains(['(', '"', '%', '@']) { at } else { i });
        let (body, metadata) = line.split_at(tail);
        let location = line[at + 7..].split(|c: char| c == ',' || c.is_whitespace()).next()?;
        let (result, body) = match body.split_once(" = ") {
            Some((name, rest)) if name.starts_with('%') && !name.contains('(') => (Some(name), rest),
            _ => (None, body),
        };
        Some(Self { result, operation: Self::operation(body)?, metadata, location })
    }

    fn operation(body: &'a str) -> Option<Operation<'a>> {
        let (operator, rest) = body.split_once(' ')?;
        if OPERATORS.contains(&operator) {
            let mut at = 0;
            loop {
                let (word, _) = split_type(&rest[at..]);
                if is_integer(word) || is_float(word) || word == "ptr" {
                    break;
                }

                // Flags and predicates are plain words; anything else is a type without mutants.
                if word.is_empty() || !word.bytes().all(|b| b.is_ascii_lowercase()) {
                    return None;
                }

                at += word.len() + 1;
                (at < rest.len()).then_some(())?;
            }

            let (kind, operands) = split_type(&rest[at..]);
            let [left, right] = split(operands)[..] else { return None };
            return Some(Operation::Binary(Binary { operator, flags: rest[..at].trim_end(), kind, left, right }));
        }

        match operator {
            "fneg" => {
                let words: Vec<&str> = rest.split(' ').collect();
                let [.., kind, value] = words[..] else { return None };
                is_float(kind).then_some(Operation::FloatNegate(kind, value))
            }
            "store" | "ret" => {
                let (value, after) = match split(rest).first() {
                    Some(first) => rest.split_at(first.len()),
                    None => return None,
                };
                let (kind, value) = split_type(value);
                (is_integer(kind) || is_float(kind)).then_some(Operation::Use(operator, kind, value, after))
            }
            "call" | "invoke" | "tail" | "notail" => Self::call(body),
            _ => None,
        }
    }

    fn call(body: &'a str) -> Option<Operation<'a>> {
        // The name is the first @ outside brackets and quotes; an indirect call has none.
        let (mut depth, mut quoted, mut name) = (0, false, None);
        for (i, b) in body.bytes().enumerate() {
            match b {
                b'@' if depth == 0 && !quoted => {
                    name = Some(i);
                    break;
                }
                b'"' => quoted = !quoted,
                _ if quoted => {}
                b'(' | b'[' | b'{' | b'<' => depth += 1,
                b')' | b']' | b'}' | b'>' => depth -= 1,
                _ => {}
            }
        }

        let start = name?;
        let quoted_name = body[start + 1..].starts_with('"');
        let open = if quoted_name { start + 2 + body[start + 2..].find('"')? + 1 } else { start + body[start..].find('(')? };
        body[open..].starts_with('(').then_some(())?;
        let (mut depth, mut quoted, mut close) = (0, false, None);
        for (i, b) in body.bytes().enumerate().skip(open) {
            match b {
                b'"' => quoted = !quoted,
                _ if quoted => {}
                b'(' => depth += 1,
                b')' => {
                    depth -= 1;
                    if depth == 0 {
                        close = Some(i);
                        break;
                    }
                }
                _ => {}
            }
        }

        let close = close?;
        let arguments = split(&body[open + 1..close]);
        let before = body[..start].trim_end();
        // Right before the name stands what it returns, or the whole type of a variadic function.
        let kind = if before.ends_with(')') { &before[..before.rfind('(')?] } else { before }.trim_end();
        let kind = if let Some(s) = kind.strip_suffix('}') { &kind[s.rfind('{')?..] } else { kind.rsplit(' ').next()? };
        let call = Call { before, name: &body[start..open], arguments, after: &body[close + 1..], kind };
        if let Some(intrinsic) = call.name.strip_prefix("@llvm.") {
            let (operator, rest) = intrinsic.split_once(".with.overflow.")?;
            let [left, right] = call.arguments[..] else { return None };
            let (operand, left) = split_type(left);
            (is_integer(rest) && operand == rest).then_some(())?;
            let binary = Binary { operator: &operator[1..], flags: "", kind: operand, left, right: split_type(right).1 };
            return Some(Operation::Overflowing(binary, operator.starts_with('s')));
        }

        Some(Operation::Call(call))
    }
}

/// An integer constant.
pub fn integer(value: &str) -> Option<i64> {
    match value {
        "true" => Some(1),
        "false" => Some(0),
        _ => value.parse().ok(),
    }
}

/// A floating-point constant, in one of its two forms.
pub fn float(value: &str) -> Option<f64> {
    match value.strip_prefix("0x") {
        Some(bits) => u64::from_str_radix(bits, 16).ok().map(f64::from_bits),
        None if value.starts_with(|c: char| c.is_ascii_digit() || c == '-') => value.parse().ok(),
        None => None,
    }
}

/// A floating-point constant as every LLVM version reads it. One of type `float` has to be exact in it.
pub fn write_float(kind: &str, value: f64) -> String {
    let value = if kind == "float" { value as f32 as f64 } else { value };
    format!("0x{:016X}", value.to_bits())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn operation(line: &str) -> Operation<'_> {
        Instruction::read(line).unwrap().operation
    }

    #[test]
    fn arithmetic_is_read_with_its_flags() {
        let instruction = Instruction::read("  %24 = add nsw i32 %22, -5, !dbg !713, !tbaa !665").unwrap();
        assert_eq!((instruction.result, instruction.location, instruction.metadata), (Some("%24"), "!713", ", !dbg !713, !tbaa !665"));
        assert_eq!(
            instruction.operation,
            Operation::Binary(Binary { operator: "add", flags: "nsw", kind: "i32", left: "%22", right: "-5" })
        );
        let compared = operation("%cmp = icmp samesign ult i64 %a, 7, !dbg !1");
        assert_eq!(compared, Operation::Binary(Binary { operator: "icmp", flags: "samesign ult", kind: "i64", left: "%a", right: "7" }));
        assert!(Instruction::read("%v = add <4 x i32> %a, %b, !dbg !1").is_none());
        assert!(Instruction::read("%v = add i32 %a, %b").is_none());
    }

    #[test]
    fn calls_are_read_with_their_arguments() {
        let Operation::Call(call) =
            operation("%29 = call noundef i32 @_Z2mxIiET_S0_S0_(i32 noundef %28, i32 noundef 10) #3 [ \"x\"(i32 1) ], !dbg !720")
        else {
            panic!()
        };
        assert_eq!((call.before, call.name, call.kind), ("call noundef i32", "@_Z2mxIiET_S0_S0_", "i32"));
        assert_eq!(call.arguments, ["i32 noundef %28", "i32 noundef 10"]);
        assert_eq!(call.after, " #3 [ \"x\"(i32 1) ]");
        let Operation::Call(call) =
            operation("invoke void @\"a(b)\"(ptr noundef nonnull align 8 dereferenceable(24) %0) to label %5 unwind label %6, !dbg !7")
        else {
            panic!()
        };
        assert_eq!((call.name, call.kind, call.after), ("@\"a(b)\"", "void", " to label %5 unwind label %6"));
        let Operation::Call(call) = operation("%1 = call i32 (ptr, ...) @printf(ptr @.str, i32 5), !dbg !7") else { panic!() };
        assert_eq!(call.kind, "i32");
        assert!(Instruction::read("%1 = call i32 %f(i32 5), !dbg !7").is_none());
        assert!(Instruction::read("call void @llvm.lifetime.end.p0(i64 4, ptr %7) #15, !dbg !715").is_none());
    }

    #[test]
    fn checked_arithmetic_is_arithmetic() {
        assert_eq!(
            operation("%0 = call { i32, i1 } @llvm.ssub.with.overflow.i32(i32 %a, i32 5), !dbg !451"),
            Operation::Overflowing(Binary { operator: "sub", flags: "", kind: "i32", left: "%a", right: "5" }, true)
        );
    }

    #[test]
    fn other_uses_of_values() {
        assert_eq!(operation("store i32 0, ptr %3, align 4, !dbg !7"), Operation::Use("store", "i32", "0", ", ptr %3, align 4"));
        assert_eq!(operation("ret double 1.500000e+00, !dbg !7"), Operation::Use("ret", "double", "1.500000e+00", ""));
        assert_eq!(operation("%4 = fneg fast double %3, !dbg !8"), Operation::FloatNegate("double", "%3"));
        assert!(Instruction::read("ret void, !dbg !7").is_none());
        assert!(Instruction::read("store ptr %0, ptr %3, align 8, !dbg !7").is_none());
        assert_eq!((float("0x3FF8000000000000"), float("2.500000e+00"), float("%x")), (Some(1.5), Some(2.5), None));
        assert_eq!(write_float("float", 1.1), "0x3FF19999A0000000");
    }

    #[test]
    fn metadata_leads_to_the_source() {
        let text = r#"
!3 = !DIFile(filename: "src/a, \22b\22.c", directory: "/p/build/..", checksumkind: CSK_MD5, checksum: "0")
!4 = distinct !DISubprogram(name: "f(x)", scope: !3, file: !3, line: 1, type: !5, unit: !2)
!5 = !DISubroutineType(types: !6)
!6 = !{null, !9}
!7 = distinct !DILexicalBlock(scope: !4, line: 4, column: 3)
!8 = !DILocation(line: 5, column: 9, scope: !7, inlinedAt: !1)
!10 = !DILocation(line: 0, scope: !7)
"#;
        let metadata = Metadata::read(text);
        let place = metadata.place("!8").unwrap();
        assert_eq!((place.file.to_str().unwrap(), place.line, place.column), ("/p/src/a, \"b\".c", 5, 9));
        assert!(metadata.place("!10").is_none());
        assert!(metadata.returns_nothing("!4"));
    }
}
