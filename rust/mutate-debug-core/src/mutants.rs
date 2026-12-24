//! The mutants as the reports show them, and their numbers and keys.

use std::collections::{BTreeMap, HashMap};

use serde::Serialize;
use sha2::{Digest, Sha256};

use crate::files::Sources;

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

/// A change of one operator in the source, before it has an id.
pub struct Candidate {
    pub mutator: &'static str,
    pub token_start: usize,
    pub token_end: usize,
    pub replacement_text: String,
    pub description: String,
}

/// Makes one mutant of all the instructions that come from the same operator, in the order of the source.
pub fn number<P>(found: Vec<(String, Candidate, P)>, sources: &Sources) -> Vec<(Mutant, Vec<P>)> {
    let mut merged: BTreeMap<(String, usize, &'static str), (Candidate, Vec<P>)> = BTreeMap::new();
    for (path, candidate, placement) in found {
        merged.entry((path, candidate.token_start, candidate.mutator)).or_insert_with(|| (candidate, Vec::new())).1.push(placement);
    }

    let mut mutants = Vec::new();
    let mut occurrences: HashMap<String, u32> = HashMap::new();
    for ((path, start, mutator), (candidate, placements)) in merged {
        let source = &sources[&path];
        let (start_line, start_column) = source.position(start);
        let (end_line, end_column) = source.position(candidate.token_end);
        let span_start = source.utf16_offset(start);
        let line = source.text.lines().nth(start_line as usize - 1).unwrap_or("").trim();
        let identity = format!("{path}\0{mutator}\0{line}");
        let occurrence = occurrences.entry(identity.clone()).or_default();
        *occurrence += 1;
        let key = Sha256::digest(format!("{identity}\0{occurrence}"))[..16].iter().map(|b| format!("{b:02x}")).collect();
        let mutant = Mutant {
            id: mutants.len() as u32 + 1,
            key,
            mutator_id: mutator,
            description: candidate.description,
            file_path: path,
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
            instructions: placements.len(),
        };
        mutants.push((mutant, placements));
    }

    mutants
}

/// True when `pattern` (an id, or a `group.*` prefix such as `wasm.*` or `wasm.arith.*`) names mutator `id`.
pub fn matches(pattern: &str, id: &str) -> bool {
    match pattern.strip_suffix('*') {
        Some(prefix) if prefix.ends_with('.') => id.starts_with(prefix),
        _ => pattern == id,
    }
}
