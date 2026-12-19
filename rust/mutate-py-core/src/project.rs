//! Finds the files to mutate in a Python project, numbers their mutants (files sorted by path, then source
//! order) and writes the instrumented files.

use std::collections::{BTreeMap, HashSet};
use std::path::Path;

use globset::{GlobSet, GlobSetBuilder};
use serde::Serialize;
use walkdir::WalkDir;

use crate::analyze::{self, Analysis};
use crate::lines::LineIndex;
use crate::mutators;
use crate::place;

pub const DEFAULT_INCLUDE: &[&str] = &["**/*.py"];
pub const DEFAULT_EXCLUDE: &[&str] = &[
    "**/test_*.py",
    "**/*_test.py",
    "**/tests/**",
    "**/test/**",
    "**/testing/**",
    "**/conftest.py",
    "setup.py",
    "noxfile.py",
    "docs/**",
    "**/.mutate/**",
    "**/build/**",
    "**/dist/**",
    "**/site-packages/**",
];

/// Folders that never hold the project's own code.
const SKIPPED_FOLDERS: &[&str] = &[
    ".git",
    ".venv",
    "venv",
    ".tox",
    ".nox",
    "node_modules",
    "__pycache__",
    ".mutate",
    ".pytest_cache",
    ".mypy_cache",
];

fn glob_set(patterns: &[String]) -> Result<GlobSet, String> {
    let mut builder = GlobSetBuilder::new();
    for pattern in patterns {
        let glob = globset::GlobBuilder::new(pattern)
            .literal_separator(true)
            .build()
            .map_err(|e| format!("{pattern}: {e}"))?;
        builder.add(glob);
    }

    builder.build().map_err(|e| e.to_string())
}

/// Relative, forward-slash paths of the files to mutate under `root`, sorted. A pattern starting with ! excludes.
pub fn find_files(root: &Path, patterns: &[String]) -> Result<Vec<String>, String> {
    let mut include: Vec<String> = patterns
        .iter()
        .filter(|p| !p.starts_with('!'))
        .cloned()
        .collect();
    if include.is_empty() {
        include = DEFAULT_INCLUDE.iter().map(|p| p.to_string()).collect();
    }

    let mut exclude: Vec<String> = DEFAULT_EXCLUDE.iter().map(|p| p.to_string()).collect();
    exclude.extend(
        patterns
            .iter()
            .filter_map(|p| p.strip_prefix('!'))
            .map(str::to_string),
    );
    let (include, exclude) = (glob_set(&include)?, glob_set(&exclude)?);

    let mut found = Vec::new();
    let walker = WalkDir::new(root).into_iter().filter_entry(|e| {
        e.depth() == 0
            || !e.file_type().is_dir()
            || (!SKIPPED_FOLDERS.iter().any(|f| e.file_name() == *f)
                && !e.path().join("pyvenv.cfg").exists())
    });
    for entry in walker.filter_map(Result::ok) {
        if !entry.file_type().is_file() {
            continue;
        }

        let Ok(relative) = entry.path().strip_prefix(root) else {
            continue;
        };
        let relative = relative
            .components()
            .map(|c| c.as_os_str().to_string_lossy())
            .collect::<Vec<_>>()
            .join("/");
        if relative.ends_with(".py") && include.is_match(&relative) && !exclude.is_match(&relative)
        {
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
    pub status: &'static str,
    /// Runs when its module is imported, so each run needs a fresh process.
    #[serde(rename = "static")]
    pub is_static: bool,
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
    let descriptions: BTreeMap<&str, String> = mutators::catalog().into_iter().collect();
    let mut project = Project {
        mutants: Vec::new(),
        files: Vec::new(),
        errors: Vec::new(),
    };
    for file in files {
        let source = match std::fs::read_to_string(root.join(file)) {
            Ok(source) => source,
            Err(error) => {
                project.errors.push(format!("{file}: {error}"));
                continue;
            }
        };
        let source = source.strip_prefix('\u{feff}').unwrap_or(&source);

        let analysis = match analyze::analyze(source, file, &enabled) {
            Ok(analysis) => analysis,
            Err(error) => {
                project.errors.push(format!("{file}:{error}"));
                continue;
            }
        };

        let first_id = project.mutants.len() as u32 + 1;
        let lines = LineIndex::new(&analysis.source);
        for m in &analysis.mutations {
            let (start_line, start_column) = lines.position(m.start as u32);
            let (end_line, end_column) = lines.position(m.end as u32);
            let span_start = lines.utf16_offset(m.start as u32);
            project.mutants.push(Mutant {
                id: project.mutants.len() as u32 + 1,
                key: m.key.clone(),
                mutator_id: m.id,
                description: descriptions
                    .get(m.id)
                    .cloned()
                    .unwrap_or_else(|| m.id.to_string()),
                file_path: file.clone(),
                location: Location {
                    start_line,
                    start_column,
                    end_line,
                    end_column,
                    span_start,
                    span_length: lines.utf16_offset(m.end as u32) - span_start,
                },
                original_text: m.original_text.clone(),
                replacement_text: m.replacement_text.clone(),
                status: "Pending",
                is_static: m.is_static,
            });
        }

        project.files.push(FileAnalysis {
            path: file.clone(),
            analysis,
            first_id,
        });
    }

    project
}

/// Writes the instrumented files under `out` and returns where each mutant's code sits in them.
pub fn write(
    project: &Project,
    out: Option<&Path>,
    skip: &HashSet<u32>,
) -> Result<BTreeMap<String, Vec<[u64; 3]>>, String> {
    let mut placed = BTreeMap::new();
    for file in &project.files {
        if file.analysis.mutations.is_empty() {
            continue;
        }

        let first = file.first_id;
        let instrumented = place::place(&file.analysis, &|i| first + i as u32, skip);
        if let Some(out) = out {
            let path = out.join(&file.path);
            if let Some(parent) = path.parent() {
                std::fs::create_dir_all(parent).map_err(|e| format!("{}: {e}", file.path))?;
            }

            std::fs::write(&path, &instrumented.code).map_err(|e| format!("{}: {e}", file.path))?;
        }

        placed.insert(
            file.path.clone(),
            instrumented
                .placed
                .iter()
                .map(|p| [p.id as u64, p.start as u64, p.end as u64])
                .collect(),
        );
    }

    Ok(placed)
}
