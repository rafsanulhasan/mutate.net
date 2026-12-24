//! Writes a module that holds every mutant behind a run-time switch, so that it is compiled once:
//! `<the operands> (if (call $is id) (then <mutated>) (else <original>))`.

use std::collections::BTreeMap;

use anyhow::Result;
use wasm_encoder::{BlockType, Encode, Instruction as Emit, MemArg, MemArgTarget, ValType};
use wasmparser::ExternalKind;

use crate::analyze::Site;
use crate::module::{self, CODE, EXPORT, FUNCTION, GLOBAL, MEMORY, Module, TYPE};

/// The exported globals that drive the switch: which mutant is active (0 for none, -1 to count what is reached),
/// how often it was reached, and how often it may be.
pub const ACTIVE: &str = "__mutate_active";
pub const HITS: &str = "__mutate_hits";
pub const LIMIT: &str = "__mutate_limit";
/// The memory where the coverage pass counts how often each mutant is reached (8 bytes each, by id).
pub const COUNTERS: &str = "__mutate_counters";

pub fn place(module: &Module, sites: &BTreeMap<usize, Vec<Site>>, mutants: usize) -> Result<Vec<u8>> {
    let mut sections: Vec<module::Section> = module
        .sections
        .iter()
        // Debug information would describe the old offsets.
        .filter(|s| s.id != 0 || !custom_name(s).starts_with(".debug_") && custom_name(s) != "sourceMappingURL")
        .map(|s| module::Section { id: s.id, content: s.content.clone() })
        .collect();

    let mut types: Vec<(Vec<ValType>, Vec<ValType>)> = vec![(vec![ValType::I32], vec![ValType::I32])];
    let is = module.function_types.len() as u32;
    let first_type = module.types.len() as u32;

    let mut code = module::leb(module.functions.len() as u32 + 1);
    let content = module.section(CODE);
    for (f, function) in module.functions.iter().enumerate() {
        let mut body = Vec::with_capacity(function.end - function.start);
        let mut at = function.start;
        for site in sites.get(&f).map_or(&[][..], |s| s) {
            body.extend(&content[at..site.start]);
            let signature = (site.parameters.clone(), site.results.clone());
            let t = types.iter().position(|t| *t == signature).unwrap_or_else(|| {
                types.push(signature);
                types.len() - 1
            }) as u32;
            for change in &site.changes {
                Emit::I32Const(change.id as i32).encode(&mut body);
                Emit::Call(is).encode(&mut body);
                Emit::If(BlockType::FunctionType(first_type + t)).encode(&mut body);
                body.extend(&change.code);
                Emit::Else.encode(&mut body);
            }

            body.extend(&content[site.start..site.end]);
            for _ in &site.changes {
                Emit::End.encode(&mut body);
            }

            at = site.end;
        }

        body.extend(&content[at..function.end]);
        code.extend(module::leb(body.len() as u32));
        code.extend(body);
    }

    let switch = switch(module.globals, module.memories);
    code.extend(module::leb(switch.len() as u32));
    code.extend(switch);
    if let Some(section) = sections.iter_mut().find(|s| s.id == CODE) {
        section.content = code;
    }

    let mut entries = Vec::new();
    for (parameters, results) in &types {
        entries.push(0x60);
        parameters.as_slice().encode(&mut entries);
        results.as_slice().encode(&mut entries);
    }

    module::append(&mut sections, TYPE, types.len() as u32, &entries);
    module::append(&mut sections, FUNCTION, 1, &module::leb(first_type));
    let pages = ((mutants + 1) * 8).div_ceil(65536) as u32;
    module::append(&mut sections, MEMORY, 1, &[vec![0], module::leb(pages)].concat());

    let mut globals = Vec::new();
    for ty in [ValType::I32, ValType::I64, ValType::I64] {
        ty.encode(&mut globals);
        globals.push(1);
        if ty == ValType::I32 { Emit::I32Const(0) } else { Emit::I64Const(0) }.encode(&mut globals);
        Emit::End.encode(&mut globals);
    }

    module::append(&mut sections, GLOBAL, 3, &globals);
    let mut exports = Vec::new();
    for (name, kind, index) in [
        (ACTIVE, ExternalKind::Global, module.globals),
        (HITS, ExternalKind::Global, module.globals + 1),
        (LIMIT, ExternalKind::Global, module.globals + 2),
        (COUNTERS, ExternalKind::Memory, module.memories),
    ] {
        name.encode(&mut exports);
        exports.push(if kind == ExternalKind::Memory { 2 } else { 3 });
        exports.extend(module::leb(index));
    }

    module::append(&mut sections, EXPORT, 4, &exports);
    Ok(module::write(&sections))
}

fn custom_name(section: &module::Section) -> String {
    wasmparser::BinaryReader::new(&section.content, 0).read_string().unwrap_or("").to_string()
}

/// The body of `is(id)`: 1 when mutant `id` is active. It counts how often that is asked, and stops the program past the limit.
fn switch(first_global: u32, memory: u32) -> Vec<u8> {
    let (active, hits, limit) = (first_global, first_global + 1, first_global + 2);
    let counter = MemArg { offset: 0, align: 3, target: MemArgTarget::Memory(memory), ordering: None };
    let mut body = vec![0]; // no locals
    for instruction in [
        Emit::GlobalGet(active),
        Emit::LocalGet(0),
        Emit::I32Ne,
        Emit::If(BlockType::Empty),
        Emit::GlobalGet(active),
        Emit::I32Const(-1),
        Emit::I32Eq,
        Emit::If(BlockType::Empty),
        Emit::LocalGet(0),
        Emit::I32Const(3),
        Emit::I32Shl,
        Emit::LocalGet(0),
        Emit::I32Const(3),
        Emit::I32Shl,
        Emit::I64Load(counter),
        Emit::I64Const(1),
        Emit::I64Add,
        Emit::I64Store(counter),
        Emit::End,
        Emit::I32Const(0),
        Emit::Return,
        Emit::End,
        Emit::GlobalGet(hits),
        Emit::I64Const(1),
        Emit::I64Add,
        Emit::GlobalSet(hits),
        Emit::GlobalGet(limit),
        Emit::I64Const(0),
        Emit::I64Ne,
        Emit::If(BlockType::Empty),
        Emit::GlobalGet(hits),
        Emit::GlobalGet(limit),
        Emit::I64GtU,
        Emit::If(BlockType::Empty),
        Emit::Unreachable,
        Emit::End,
        Emit::End,
        Emit::I32Const(1),
        Emit::End,
    ] {
        instruction.encode(&mut body);
    }

    body
}
