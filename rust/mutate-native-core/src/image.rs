//! A linked program: its code, its debug information and what its symbols tell.

use std::borrow::Cow;
use std::collections::HashMap;
use std::path::Path;

use crate::insn::Processor;
use anyhow::{Context, Result, bail};
use mutate_debug_core::debug::DebugInfo;
use mutate_debug_core::harness::Harness;
use object::{Architecture, BinaryFormat, Object, ObjectKind, ObjectSection, ObjectSymbol, SectionKind};

/// Code at the address the linker gave it.
pub struct Code {
    pub address: u64,
    pub bytes: Vec<u8>,
}

pub struct Image {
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

impl Image {
    pub fn read(path: &Path) -> Result<Self> {
        let bytes = std::fs::read(path)?;
        let file = object::File::parse(&*bytes).context("it is not a program")?;
        if file.format() != BinaryFormat::Elf {
            bail!("only programs for Linux (ELF) can be mutated for now");
        }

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
        let debug = DebugInfo::read(
            |name| file.section_by_name(name).and_then(|s| s.uncompressed_data().ok()).unwrap_or(Cow::Borrowed(&[])),
            &is_code,
        )
        .context("its debug information cannot be read")?;
        let functions: HashMap<u64, String> = file
            .symbols()
            // Arm64 marks where code and data start.
            .filter(|s| s.is_definition() && !s.name().is_ok_and(|n| n.starts_with("$x") || n.starts_with("$d")))
            .filter_map(|s| Some((s.address(), format!("{:#}", rustc_demangle::demangle(s.name().ok()?)))))
            .collect();
        let has = |part: &str| functions.values().any(|n| n.contains(part));
        let harness = Harness::detect(functions.values().map(String::as_str));
        Ok(Self { processor, harness, sanitized: has("__asan_init") || has("__tsan_init"), entry: file.entry(), code, debug, functions })
    }

    /// The bytes from `start` up to `end`.
    pub fn bytes(&self, start: u64, end: u64) -> Option<&[u8]> {
        let code = self.code.iter().find(|c| c.address <= start && end <= c.address + c.bytes.len() as u64)?;
        Some(&code.bytes[(start - code.address) as usize..(end - code.address) as usize])
    }
}
