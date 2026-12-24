//! Reads the DWARF debug information of a module: which source position each instruction was compiled from, and which
//! functions return nothing.

use std::borrow::Cow;
use std::collections::HashMap;
use std::path::{Component, Path, PathBuf};

use anyhow::Result;
use gimli::{AttributeValue, EndianSlice, LittleEndian};

use crate::module::Module;

type Slice<'a> = EndianSlice<'a, LittleEndian>;

/// Instructions from `start` up to `end` (in the code section) come from one place.
#[derive(Clone, Copy, Debug)]
pub struct Row {
    pub start: u64,
    pub end: u64,
    pub file: u32,
    pub line: u32,
    pub column: u32,
}

pub struct Subprogram {
    pub name: String,
    pub returns_value: bool,
}

#[derive(Default)]
pub struct DebugInfo {
    pub files: Vec<PathBuf>,
    pub rows: Vec<Row>,
    /// Functions by where their code starts.
    pub subprograms: HashMap<u64, Subprogram>,
}

impl DebugInfo {
    pub fn read(module: &Module) -> Result<Self> {
        let sections = gimli::DwarfSections::load(|id| Ok::<_, gimli::Error>(Cow::Borrowed(module.custom(id.name()).unwrap_or(&[]))))?;
        let dwarf = sections.borrow(|section| EndianSlice::new(section, LittleEndian));
        let code_length = module.section(crate::module::CODE).len() as u64;
        let mut info = DebugInfo::default();
        let mut file_ids = HashMap::new();
        let mut units = dwarf.units();
        while let Some(header) = units.next()? {
            let unit = dwarf.unit(header)?;
            info.read_lines(&dwarf, &unit, code_length, &mut file_ids)?;
            info.read_functions(&dwarf, &unit, code_length)?;
        }

        info.rows.sort_by_key(|r| (r.start, r.end));
        Ok(info)
    }

    /// The place an instruction comes from.
    pub fn row(&self, address: u64) -> Option<&Row> {
        let after = self.rows.partition_point(|r| r.start <= address);
        self.rows[..after].last().filter(|r| address < r.end && r.line > 0)
    }

    fn read_lines(
        &mut self,
        dwarf: &gimli::Dwarf<Slice>,
        unit: &gimli::Unit<Slice>,
        code_length: u64,
        ids: &mut HashMap<PathBuf, u32>,
    ) -> Result<()> {
        let Some(program) = unit.line_program.clone() else { return Ok(()) };
        let compile_dir = unit.comp_dir.map(|d| d.to_string_lossy().into_owned()).unwrap_or_default();
        let mut local: HashMap<u64, u32> = HashMap::new();
        let mut sequence: Vec<Row> = Vec::new();
        let mut rows = program.rows();
        while let Some((header, row)) = rows.next_row()? {
            if let Some(last) = sequence.last_mut() {
                last.end = row.address();
            }

            if row.end_sequence() {
                // The linker leaves the lines of functions it dropped, starting at 0 or past the code.
                if sequence.first().is_some_and(|r| r.start > 0 && r.start < code_length) {
                    self.rows.extend(sequence.iter().filter(|r| r.end > r.start));
                }

                sequence.clear();
                continue;
            }

            let file = match local.get(&row.file_index()) {
                Some(id) => *id,
                None => {
                    let mut path = PathBuf::from(&compile_dir);
                    if let Some(file) = row.file(header) {
                        if let Some(directory) = file.directory(header) {
                            path.push(dwarf.attr_string(unit, directory)?.to_string_lossy().as_ref());
                        }

                        path.push(dwarf.attr_string(unit, file.path_name())?.to_string_lossy().as_ref());
                    }

                    let path = normalize(&path);
                    let id = *ids.entry(path.clone()).or_insert_with(|| {
                        self.files.push(path);
                        self.files.len() as u32 - 1
                    });
                    local.insert(row.file_index(), id);
                    id
                }
            };
            sequence.push(Row {
                start: row.address(),
                end: row.address(),
                file,
                line: row.line().map_or(0, |l| l.get() as u32),
                column: match row.column() {
                    gimli::ColumnType::LeftEdge => 0,
                    gimli::ColumnType::Column(c) => c.get() as u32,
                },
            });
        }

        Ok(())
    }

    fn read_functions(&mut self, dwarf: &gimli::Dwarf<Slice>, unit: &gimli::Unit<Slice>, code_length: u64) -> Result<()> {
        let mut entries = unit.entries();
        while let Some(entry) = entries.next_dfs()? {
            if entry.tag() != gimli::DW_TAG_subprogram {
                continue;
            }

            let Some(AttributeValue::Addr(start)) = entry.attr_value(gimli::DW_AT_low_pc) else { continue };
            if start == 0 || start >= code_length {
                continue;
            }

            // An out-of-line function keeps its name and type in the declaration it points to.
            let (mut name, mut typed) = (None, false);
            let mut offset = Some(entry.offset());
            for _ in 0..4 {
                let Some(at) = offset else { break };
                let entry = unit.entry(at)?;
                typed |= entry.attr(gimli::DW_AT_type).is_some();
                if name.is_none()
                    && let Some(value) = entry.attr_value(gimli::DW_AT_name)
                {
                    name = Some(dwarf.attr_string(unit, value)?.to_string_lossy().into_owned());
                }

                offset = [gimli::DW_AT_abstract_origin, gimli::DW_AT_specification].into_iter().find_map(|a| match entry.attr_value(a) {
                    Some(AttributeValue::UnitRef(at)) => Some(at),
                    _ => None,
                });
            }

            if let Some(name) = name {
                self.subprograms.insert(start, Subprogram { name, returns_value: typed });
            }
        }

        Ok(())
    }
}

/// The path without `.` and `..`, which need not exist here.
pub fn normalize(path: &Path) -> PathBuf {
    let mut out = PathBuf::new();
    for component in path.components() {
        match component {
            Component::CurDir => {}
            Component::ParentDir if matches!(out.components().next_back(), Some(Component::Normal(_))) => {
                out.pop();
            }
            other => out.push(other),
        }
    }

    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn paths_are_normalized_without_the_disk() {
        assert_eq!(normalize(Path::new("/a/./b/../c.c")), Path::new("/a/c.c"));
        assert_eq!(normalize(Path::new("../c.c")), Path::new("../c.c"));
    }
}
