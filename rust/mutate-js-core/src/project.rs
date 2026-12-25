//! Finds the files to mutate in a JavaScript/TypeScript project and numbers their mutants. The numbering is the
//! Babel engine's (files sorted by path, then source order), so either engine gives a mutant the same id.

use std::path::Path;

use globset::{GlobSet, GlobSetBuilder};
use serde::Serialize;
use walkdir::WalkDir;

use crate::analyze::{self, Analysis, LineIndex};
use crate::mutators;
use crate::place;

pub const DEFAULT_INCLUDE: &[&str] = &["**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx}"];
pub const DEFAULT_EXCLUDE: &[&str] = &[
    "**/node_modules/**",
    "**/dist/**",
    "**/build/**",
    "**/coverage/**",
    "**/.mutate/**",
    "**/*.{test,spec}.*",
    "**/__tests__/**",
    "**/test/**",
    "**/tests/**",
    "**/spec/**",
    "**/*[_-]{test,spec}.*",
    "**/*Spec.*",
    "**/step_definitions/**",
    "**/features/{support,steps}/**",
    "**/*.d.ts",
    "**/*.config.*",
    "**/*.conf.*",
    "**/.mocharc.*",
    "**/cucumber.{js,mjs,cjs}",
    "**/vitest.*",
    "**/vite.*",
];

fn glob_set(patterns: &[String]) -> Result<GlobSet, String> {
    let mut builder = GlobSetBuilder::new();
    for pattern in patterns {
        let glob = globset::GlobBuilder::new(pattern).literal_separator(true).build().map_err(|e| format!("{pattern}: {e}"))?;
        builder.add(glob);
    }

    builder.build().map_err(|e| e.to_string())
}

/// Relative, forward-slash paths of the files to mutate under `root`, sorted. A pattern starting with ! excludes.
pub fn find_files(root: &Path, patterns: &[String]) -> Result<Vec<String>, String> {
    let mut include: Vec<String> = patterns.iter().filter(|p| !p.starts_with('!')).cloned().collect();
    if include.is_empty() {
        include = DEFAULT_INCLUDE.iter().map(|p| p.to_string()).collect();
    }

    let mut exclude: Vec<String> = DEFAULT_EXCLUDE.iter().map(|p| p.to_string()).collect();
    exclude.extend(patterns.iter().filter_map(|p| p.strip_prefix('!')).map(str::to_string));
    let (include, exclude) = (glob_set(&include)?, glob_set(&exclude)?);

    let mut found = Vec::new();
    let walker = WalkDir::new(root).into_iter().filter_entry(|e| e.depth() == 0 || e.file_name() != "node_modules");
    for entry in walker.filter_map(Result::ok) {
        if !entry.file_type().is_file() {
            continue;
        }

        let Ok(relative) = entry.path().strip_prefix(root) else { continue };
        let relative = relative.components().map(|c| c.as_os_str().to_string_lossy()).collect::<Vec<_>>().join("/");
        if include.is_match(&relative) && !exclude.is_match(&relative) {
            found.push(relative);
        }
    }

    found.sort();
    Ok(found)
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Location {
    pub start_line: u32,
    pub start_column: u32,
    pub end_line: u32,
    pub end_column: u32,
    /// UTF-16 offset, as JavaScript and .NET count.
    pub span_start: u32,
    pub span_length: u32,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Mutant {
    pub id: u32,
    pub key: String,
    pub mutator_id: &'static str,
    pub description: &'static str,
    pub file_path: String,
    pub location: Location,
    pub original_text: String,
    pub replacement_text: String,
    pub status: &'static str,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub status_reason: Option<&'static str>,
    /// The code runs one time per process, whichever test comes first.
    #[serde(rename = "static", skip_serializing_if = "std::ops::Not::not")]
    pub runs_once: bool,
}

pub struct FileAnalysis {
    pub path: String,
    pub analysis: Analysis,
    pub first_id: u32,
}

pub struct Project {
    pub mutants: Vec<Mutant>,
    pub files: Vec<FileAnalysis>,
    pub errors: Vec<String>,
}

pub fn analyze_project(root: &Path, files: &[String], exclude_mutators: &[String]) -> Project {
    let enabled = |id: &str| !exclude_mutators.iter().any(|p| mutators::matches(p, id));
    let mut project = Project { mutants: Vec::new(), files: Vec::new(), errors: Vec::new() };
    for file in files {
        let source = match std::fs::read_to_string(root.join(file)) {
            Ok(source) => source,
            Err(error) => {
                project.errors.push(format!("{file}: {error}"));
                continue;
            }
        };

        let analysis = match analyze::analyze(&source, file, &enabled) {
            Ok(analysis) => analysis,
            Err(error) => {
                project.errors.push(format!("{file}: {error}"));
                continue;
            }
        };

        let first_id = project.mutants.len() as u32 + 1;
        let lines = LineIndex::new(&analysis.source);
        for m in &analysis.mutations {
            let (start_line, start_column) = lines.position(m.start);
            let (end_line, end_column) = lines.position(m.end);
            let span_start = lines.utf16_offset(m.start);
            project.mutants.push(Mutant {
                id: project.mutants.len() as u32 + 1,
                key: m.key.clone(),
                mutator_id: m.id,
                description: m.id,
                file_path: file.clone(),
                location: Location {
                    start_line,
                    start_column,
                    end_line,
                    end_column,
                    span_start,
                    span_length: lines.utf16_offset(m.end) - span_start,
                },
                original_text: m.original_text.clone(),
                replacement_text: m.replacement_text.clone(),
                status: if m.suppressed { "Ignored" } else { "Pending" },
                status_reason: m.suppressed.then_some("Disabled by a mutate-disable-next-line comment."),
                runs_once: m.runs_once,
            });
        }

        project.files.push(FileAnalysis { path: file.clone(), analysis, first_id });
    }

    project
}

/// The instrumented code of one analyzed file.
pub fn instrument_file(file: &FileAnalysis) -> String {
    place::place(&file.analysis, &|index| file.first_id + index as u32)
}
