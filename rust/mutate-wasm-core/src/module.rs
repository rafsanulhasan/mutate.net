//! Reads a core WebAssembly module, keeping its sections as bytes so that what is not mutated is written back unchanged.

use std::borrow::Cow;

use anyhow::{Context, Result, bail};
use mutate_debug_core::debug::DebugInfo;
use wasmparser::{BinaryReader, CompositeInnerType, Operator, Parser, Payload, SubType, TypeRef};

pub const TYPE: u8 = 1;
pub const FUNCTION: u8 = 3;
pub const MEMORY: u8 = 5;
pub const GLOBAL: u8 = 6;
pub const EXPORT: u8 = 7;
pub const CODE: u8 = 10;

pub struct Section {
    pub id: u8,
    pub content: Vec<u8>,
}

pub struct Function {
    /// The start of the body (its local declarations), counted from the start of the code section's content, as DWARF counts.
    pub start: usize,
    pub end: usize,
    /// The first instruction.
    pub code: usize,
}

pub struct Module {
    pub sections: Vec<Section>,
    pub types: Vec<SubType>,
    /// The type of every function, imported ones first.
    pub function_types: Vec<u32>,
    pub imported_functions: usize,
    pub functions: Vec<Function>,
    pub globals: u32,
    pub memories: u32,
    /// Function names from the name section, by function index.
    pub names: std::collections::HashMap<u32, String>,
}

/// An instruction and where it is in the code section's content.
pub struct Instruction<'a> {
    pub operator: Operator<'a>,
    pub start: usize,
    pub end: usize,
}

impl Module {
    pub fn read(bytes: &[u8]) -> Result<Self> {
        if !Parser::is_core_wasm(bytes) {
            if Parser::is_component(bytes) {
                bail!("it is a WebAssembly component; only core modules are supported (build for wasm32-wasip1, not wasip2)");
            }

            bail!("it is not a WebAssembly module");
        }

        let mut module = Module {
            sections: split(bytes)?,
            types: Vec::new(),
            function_types: Vec::new(),
            imported_functions: 0,
            functions: Vec::new(),
            globals: 0,
            memories: 0,
            names: Default::default(),
        };
        let mut code_start = 0;
        for payload in Parser::new(0).parse_all(bytes) {
            match payload? {
                Payload::TypeSection(reader) => {
                    for group in reader {
                        module.types.extend(group?.into_types());
                    }
                }
                Payload::ImportSection(reader) => {
                    for import in reader.into_imports() {
                        match import?.ty {
                            TypeRef::Func(index) | TypeRef::FuncExact(index) => {
                                module.function_types.push(index);
                                module.imported_functions += 1;
                            }
                            TypeRef::Global(_) => module.globals += 1,
                            TypeRef::Memory(_) => module.memories += 1,
                            _ => {}
                        }
                    }
                }
                Payload::FunctionSection(reader) => {
                    for index in reader {
                        module.function_types.push(index?);
                    }
                }
                Payload::GlobalSection(reader) => module.globals += reader.count(),
                Payload::MemorySection(reader) => module.memories += reader.count(),
                Payload::CodeSectionStart { unchecked_range, .. } => code_start = unchecked_range.start,
                Payload::CodeSectionEntry(body) => module.functions.push(Function {
                    start: (body.range().start - code_start) as usize,
                    end: (body.range().end - code_start) as usize,
                    code: (body.get_operators_reader()?.original_position() - code_start) as usize,
                }),
                Payload::CustomSection(section) if section.name() == "name" => {
                    if let wasmparser::KnownCustom::Name(reader) = section.as_known() {
                        for subsection in reader.into_iter().flatten() {
                            if let wasmparser::Name::Function(map) = subsection {
                                module.names.extend(map.into_iter().flatten().map(|n| (n.index, n.name.to_string())));
                            }
                        }
                    }
                }
                _ => {}
            }
        }

        Ok(module)
    }

    pub fn section(&self, id: u8) -> &[u8] {
        self.sections.iter().find(|s| s.id == id).map_or(&[], |s| &s.content)
    }

    pub fn debug_info(&self) -> Result<DebugInfo> {
        let code_length = self.section(CODE).len() as u64;
        DebugInfo::read(|name| Cow::Borrowed(self.custom(name).unwrap_or(&[])), &|address| address > 0 && address < code_length)
    }

    pub fn custom(&self, name: &str) -> Option<&[u8]> {
        self.sections.iter().filter(|s| s.id == 0).find_map(|s| {
            let mut reader = BinaryReader::new(&s.content, 0);
            (reader.read_string().ok()? == name).then(|| &s.content[reader.original_position() as usize..])
        })
    }

    pub fn instructions(&self, function: &Function) -> Result<Vec<Instruction<'_>>> {
        let code = BinaryReader::new(&self.section(CODE)[function.code..function.end], function.code as u64);
        let mut reader = wasmparser::OperatorsReader::new(code);
        let mut found = Vec::new();
        while !reader.eof() {
            let start = reader.original_position() as usize;
            let operator = reader.read().context("unknown instruction")?;
            found.push(Instruction { operator, start, end: reader.original_position() as usize });
        }

        Ok(found)
    }

    /// The numbers of parameters and results of a function type.
    fn signature(&self, type_index: u32) -> Option<(u32, u32)> {
        match &self.types.get(type_index as usize)?.composite_type.inner {
            CompositeInnerType::Func(f) => Some((f.params().len() as u32, f.results().len() as u32)),
            _ => None,
        }
    }

    pub fn function_signature(&self, function: u32) -> Option<(u32, u32)> {
        self.signature(*self.function_types.get(function as usize)?)
    }

    /// How many values an instruction takes from the stack and puts there; None for control flow and unknown ones.
    pub fn arity(&self, operator: &Operator) -> Option<(u32, u32)> {
        match operator {
            Operator::Call { function_index } => self.function_signature(*function_index),
            Operator::CallIndirect { type_index, .. } => self.signature(*type_index).map(|(p, r)| (p + 1, r)),
            Operator::Block { .. }
            | Operator::Loop { .. }
            | Operator::If { .. }
            | Operator::Else
            | Operator::End
            | Operator::Br { .. }
            | Operator::BrIf { .. }
            | Operator::BrTable { .. }
            | Operator::Return
            | Operator::Unreachable => None,
            other => other.operator_arity(&NoTypes),
        }
    }
}

/// `operator_arity` asks for types only for calls and control flow, which `arity` answers itself.
struct NoTypes;

impl wasmparser::ModuleArity for NoTypes {
    fn sub_type_at(&self, _: u32) -> Option<&SubType> {
        None
    }
    fn tag_type_arity(&self, _: u32) -> Option<(u32, u32)> {
        None
    }
    fn type_index_of_function(&self, _: u32) -> Option<u32> {
        None
    }
    fn func_type_of_cont_type(&self, _: &wasmparser::ContType) -> Option<&wasmparser::FuncType> {
        None
    }
    fn sub_type_of_ref_type(&self, _: &wasmparser::RefType) -> Option<&SubType> {
        None
    }
    fn control_stack_height(&self) -> u32 {
        0
    }
    fn label_block(&self, _: u32) -> Option<(wasmparser::BlockType, wasmparser::FrameKind)> {
        None
    }
}

fn split(bytes: &[u8]) -> Result<Vec<Section>> {
    let mut reader = BinaryReader::new(&bytes[8..], 8);
    let mut sections = Vec::new();
    while !reader.eof() {
        let id = reader.read_u8()?;
        let size = reader.read_var_u32()? as usize;
        sections.push(Section { id, content: reader.read_bytes(size)?.to_vec() });
    }

    Ok(sections)
}

/// Appends entries to a section that starts with a count, adding the section in its place when the module has none.
pub fn append(sections: &mut Vec<Section>, id: u8, count: u32, entries: &[u8]) {
    // The order the format asks for, which is not the order of the ids: tags come after memories, the data count before the code.
    let rank = |id: u8| [1, 2, 3, 4, 5, 13, 6, 7, 8, 9, 12, 10, 11].iter().position(|i| *i == id);
    match sections.iter_mut().find(|s| s.id == id) {
        Some(section) => {
            let mut reader = BinaryReader::new(&section.content, 0);
            let old = reader.read_var_u32().unwrap_or(0);
            let mut content = leb(old + count);
            content.extend(&section.content[reader.original_position() as usize..]);
            content.extend(entries);
            section.content = content;
        }
        None => {
            let mut content = leb(count);
            content.extend(entries);
            let at = sections.iter().position(|s| s.id != 0 && rank(s.id) > rank(id)).unwrap_or(sections.len());
            sections.insert(at, Section { id, content });
        }
    }
}

pub fn leb(mut value: u32) -> Vec<u8> {
    let mut out = Vec::new();
    loop {
        let byte = (value & 0x7f) as u8;
        value >>= 7;
        if value == 0 {
            out.push(byte);
            return out;
        }

        out.push(byte | 0x80);
    }
}

pub fn write(sections: &[Section]) -> Vec<u8> {
    let mut out = b"\0asm\x01\0\0\0".to_vec();
    for section in sections {
        out.push(section.id);
        out.extend(leb(section.content.len() as u32));
        out.extend(&section.content);
    }

    out
}
