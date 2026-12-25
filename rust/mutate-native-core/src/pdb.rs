//! Reads a program database, where compilers for Windows (MSVC, clang-cl, Rust's msvc targets) put the debug information.

use std::collections::HashMap;
use std::path::{Path, PathBuf};

use anyhow::{Context, Result, bail};
use mutate_debug_core::debug::{DebugInfo, Row, Subprogram, normalize};
use pdb2::{FallibleIterator, PDB, PrimitiveKind, SymbolData, TypeData, TypeFinder, TypeIndex};

/// Lines that debuggers step over.
const HIDDEN: [u32; 2] = [0xF0_0F00, 0xFE_EFEE];

/// What a program says about its database.
pub struct Reference {
    pub path: String,
    pub guid: [u8; 16],
}

pub struct Database {
    pub debug: DebugInfo,
    /// The names of the functions, by where they start.
    pub functions: HashMap<u64, String>,
}

/// The database of a program: where the linker wrote it, or beside the program when that was moved.
pub fn read(program: &Path, reference: &Reference, image_base: u64) -> Result<Database> {
    // The name is a Windows path also when this is read elsewhere.
    let name = reference.path.rsplit(['\\', '/']).next().unwrap_or_default();
    let places = [PathBuf::from(&reference.path), program.with_file_name(name)];
    let Some(path) = places.iter().find(|p| p.is_file()) else {
        bail!("its debug information, {name}, is not beside it");
    };
    let what = || path.display().to_string();
    let mut pdb = PDB::open(std::fs::File::open(path).with_context(what)?).with_context(what)?;
    if !same(&reference.guid, pdb.pdb_information().with_context(what)?.guid.as_bytes()) {
        bail!("{} is of another build of the program", path.display());
    }

    read_all(&mut pdb, image_base).with_context(what)
}

/// The first three parts of an id are numbers, written in the order of the processor in one place and as they are read in
/// the other.
fn same(program: &[u8; 16], database: &[u8; 16]) -> bool {
    let mut id = *program;
    id[..4].reverse();
    id[4..6].reverse();
    id[6..8].reverse();
    id == *database
}

fn read_all(pdb: &mut PDB<std::fs::File>, image_base: u64) -> pdb2::Result<Database> {
    let map = pdb.address_map()?;
    let strings = pdb.string_table()?;
    let types = pdb.type_information()?;
    let mut finder = types.finder();
    let mut all = types.iter();
    while all.next()?.is_some() {
        finder.update(&all);
    }

    let address = |offset: pdb2::PdbInternalSectionOffset| offset.to_rva(&map).map(|rva| image_base + rva.0 as u64);
    let mut debug = DebugInfo::default();
    let mut functions = HashMap::new();
    let globals = pdb.global_symbols()?;
    let mut symbols = globals.iter();
    while let Some(symbol) = symbols.next()? {
        if let Ok(SymbolData::Public(public)) = symbol.parse()
            && public.function
            && let Some(start) = address(public.offset)
        {
            functions.insert(start, format!("{:#}", rustc_demangle::demangle(&public.name.to_string())));
        }
    }

    let mut ids: HashMap<PathBuf, u32> = HashMap::new();
    let information = pdb.debug_information()?;
    let mut modules = information.modules()?;
    while let Some(module) = modules.next()? {
        let Some(info) = pdb.module_info(&module)? else { continue };
        let mut symbols = info.symbols()?;
        while let Some(symbol) = symbols.next()? {
            if let Ok(SymbolData::Procedure(procedure)) = symbol.parse()
                && let Some(start) = address(procedure.offset)
            {
                let name = procedure.name.to_string().into_owned();
                let returns_value = !returns_nothing(&finder, procedure.type_index);
                debug.subprograms.insert(start, Subprogram { name: short(&name), returns_value });
                functions.insert(start, name);
            }
        }

        let program = info.line_program()?;
        let mut rows: Vec<Row> = Vec::new();
        let mut files: HashMap<u32, u32> = HashMap::new();
        let mut lines = program.lines();
        while let Some(line) = lines.next()? {
            let Some(start) = address(line.offset) else { continue };
            let file = match files.get(&line.file_index.0) {
                Some(id) => *id,
                None => {
                    let name = program.get_file_info(line.file_index)?.name.to_string_lossy(&strings)?.into_owned();
                    let path = normalize(Path::new(&name));
                    let id = *ids.entry(path.clone()).or_insert_with(|| {
                        debug.files.push(path);
                        debug.files.len() as u32 - 1
                    });
                    files.insert(line.file_index.0, id);
                    id
                }
            };
            rows.push(Row {
                start,
                end: line.length.map_or(0, |l| start + l as u64),
                file,
                line: if HIDDEN.contains(&line.line_start) { 0 } else { line.line_start },
                column: line.column_start.unwrap_or(0),
            });
        }

        rows.sort_by_key(|r| r.start);
        for i in 0..rows.len() {
            // Up to the next line, when the length is not given.
            if rows[i].end == 0 {
                rows[i].end = rows.get(i + 1).map_or(rows[i].start, |next| next.start);
            }
        }

        debug.rows.extend(rows.into_iter().filter(|r| r.end > r.start));
    }

    debug.rows.sort_by_key(|r| (r.start, r.end));
    Ok(Database { debug, functions })
}

fn returns_nothing(types: &TypeFinder, index: TypeIndex) -> bool {
    let of = |index| types.find(index).ok().and_then(|t| t.parse().ok());
    let returned = match of(index) {
        Some(TypeData::Procedure(procedure)) => procedure.return_type,
        Some(TypeData::MemberFunction(function)) => Some(function.return_type),
        _ => return false,
    };
    matches!(returned.and_then(of), Some(TypeData::Primitive(p)) if p.indirection.is_none() && matches!(p.kind, PrimitiveKind::Void))
}

/// A function's own name, without what it is in and the types it was made for.
fn short(name: &str) -> String {
    let mut depth = 0;
    let mut start = 0;
    let bytes = name.as_bytes();
    for (i, byte) in bytes.iter().enumerate() {
        match byte {
            b'<' => depth += 1,
            b'>' if depth > 0 => depth -= 1,
            b':' if depth == 0 => start = i + 1,
            _ => {}
        }
    }

    name[start..].split('<').next().unwrap_or("").to_string()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_function_has_its_own_name() {
        assert_eq!(short("shop::cart::total"), "total");
        assert_eq!(short("shop::impl$0::add<shop::Item, u32>"), "add");
        assert_eq!(short("Box<shop::Item>::clear"), "clear");
        assert_eq!(short("main"), "main");
    }

    #[test]
    fn a_program_knows_its_database() {
        let database = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
        assert!(same(&[3, 2, 1, 0, 5, 4, 7, 6, 8, 9, 10, 11, 12, 13, 14, 15], &database));
        assert!(!same(&[0; 16], &database));
    }
}
