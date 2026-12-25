//! A linked program: its code, its debug information and what its symbols tell.

use std::borrow::Cow;
use std::collections::HashMap;
use std::path::Path;

use crate::dsym;
use crate::insn::Processor;
use crate::pdb::{self, Reference};
use anyhow::{Context, Result, bail};
use mutate_debug_core::debug::DebugInfo;
use mutate_debug_core::harness::Harness;
use object::{Architecture, BinaryFormat, CompressedData, CompressionFormat, Object, ObjectKind, ObjectSection, ObjectSymbol, SectionKind};

/// Code at the address the linker gave it.
pub struct Code {
    pub address: u64,
    pub bytes: Vec<u8>,
}

pub struct Image {
    /// What it runs on, with the name Rust has for it.
    pub system: &'static str,
    pub processor: Processor,
    pub code: Vec<Code>,
    pub debug: DebugInfo,
    pub entry: u64,
    pub harness: Harness,
    /// The names of the functions, by where they start.
    pub functions: HashMap<u64, String>,
    /// Checks memory with a shadow of the address space, which no memory limit allows.
    pub sanitized: bool,
}

/// The contents of a part of the program.
fn section<'a>(file: &object::File<'a>, name: &str) -> Option<Cow<'a, [u8]>> {
    if let Some(section) = file.section_by_name(name) {
        return section.uncompressed_data().ok();
    }

    // Go writes compressed ones for Windows: .zdebug_line has "ZLIB", the length and the contents of .debug_line.
    let data = file.section_by_name(&name.replacen(".debug_", ".zdebug_", 1))?.data().ok()?;
    let (length, data) = data.strip_prefix(b"ZLIB")?.split_first_chunk()?;
    let compressed = CompressedData { format: CompressionFormat::Zlib, data, uncompressed_size: u64::from_be_bytes(*length) };
    compressed.decompress().ok()
}

impl Image {
    pub fn read(path: &Path) -> Result<Self> {
        let bytes = std::fs::read(path)?;
        let file = object::File::parse(&*bytes).context("it is not a program")?;
        let system = match file.format() {
            BinaryFormat::Elf => "linux",
            BinaryFormat::Pe => "windows",
            BinaryFormat::MachO => "macos",
            other => bail!("programs of the kind {other:?} cannot be mutated"),
        };

        let processor = match file.architecture() {
            Architecture::X86_64 => Processor::X64,
            Architecture::Aarch64 => Processor::Arm64,
            other => bail!("only x64 and Arm64 programs can be mutated for now, and this one is for {other:?}"),
        };

        if !matches!(file.kind(), ObjectKind::Executable | ObjectKind::Dynamic) || file.entry() == 0 {
            bail!("it is not a program that can run");
        }

        let code: Vec<Code> = file
            .sections()
            .filter(|s| s.kind() == SectionKind::Text)
            .map(|s| Ok(Code { address: s.address(), bytes: s.data()?.to_vec() }))
            .collect::<Result<_>>()?;
        let is_code = |address| code.iter().any(|c| c.address <= address && address < c.address + c.bytes.len() as u64);
        let read = |file: &object::File| {
            DebugInfo::read(|name| section(file, name).unwrap_or(Cow::Borrowed(&[])), &is_code)
                .context("its debug information cannot be read")
        };
        let mut debug = read(&file)?;
        if debug.rows.is_empty() && system == "macos" {
            let collected = dsym::read(path, file.mach_uuid().ok().flatten())?;
            debug = read(&object::File::parse(&*collected)?)?;
        }

        let mut functions: HashMap<u64, String> = file
            .symbols()
            // Arm64 marks where code and data start.
            .filter(|s| s.is_definition() && !s.name().is_ok_and(|n| n.starts_with("$x") || n.starts_with("$d")))
            .filter_map(|s| Some((s.address(), format!("{:#}", rustc_demangle::demangle(s.name().ok()?)))))
            .collect();
        if let Ok(Some(info)) = file.pdb_info() {
            let reference = Reference { path: String::from_utf8_lossy(info.path()).into_owned(), guid: info.guid() };
            match pdb::read(path, &reference, file.relative_address_base()) {
                // A C runtime built with gcc can bring its own lines, in the program.
                Ok(database) => {
                    debug.extend(database.debug);
                    functions.extend(database.functions);
                }
                Err(error) if debug.rows.is_empty() => return Err(error),
                Err(_) => {}
            }
        }

        let has = |part: &str| functions.values().any(|n| n.contains(part));
        let harness = Harness::detect(functions.values().map(String::as_str));
        Ok(Self {
            system,
            processor,
            harness,
            sanitized: has("__asan_init") || has("__tsan_init"),
            entry: file.entry(),
            code,
            debug,
            functions,
        })
    }

    /// Where the functions around some addresses start, and those after them.
    pub fn functions_around(&self, addresses: impl Iterator<Item = u64>) -> Vec<u64> {
        let mut all: Vec<u64> = self.functions.keys().chain(self.debug.subprograms.keys()).copied().collect();
        all.sort_unstable();
        all.dedup();
        let mut found: Vec<u64> = addresses
            .map(|a| all.partition_point(|f| *f <= a))
            .flat_map(|next| all[next.saturating_sub(1)..all.len().min(next + 1)].iter().copied())
            .collect();
        found.sort_unstable();
        found.dedup();
        found
    }

    /// The bytes from `start` up to `end`.
    pub fn bytes(&self, start: u64, end: u64) -> Option<&[u8]> {
        let code = self.code.iter().find(|c| c.address <= start && end <= c.address + c.bytes.len() as u64)?;
        Some(&code.bytes[(start - code.address) as usize..(end - code.address) as usize])
    }
}
