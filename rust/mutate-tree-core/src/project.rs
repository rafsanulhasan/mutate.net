//! Finds the files to mutate in a project, numbers their mutants (files sorted by path, then source
//! order) and writes the instrumented files.

use std::collections::{BTreeMap, BTreeSet, HashSet};
use std::path::{Component, Path};

use globset::{GlobSet, GlobSetBuilder};
use serde::Serialize;
use walkdir::WalkDir;

use crate::analyze::{self, Analysis};
use crate::language::Language;
use crate::lines::LineIndex;
use crate::mutators;
use crate::place;

/// Folders that never hold the project's own code.
const SKIPPED_FOLDERS: &[&str] = &[".git", ".mutate", ".gradle", ".idea", ".vs", ".vscode", "node_modules"];

fn glob_set(patterns: &[String]) -> Result<GlobSet, String> {
    let mut builder = GlobSetBuilder::new();
    for pattern in patterns {
        let glob = globset::GlobBuilder::new(pattern).literal_separator(true).build().map_err(|e| format!("{pattern}: {e}"))?;
        builder.add(glob);
    }

    builder.build().map_err(|e| e.to_string())
}

/// Relative, forward-slash paths of the files to mutate under `root`, sorted. A pattern starting with ! excludes.
/// `sources` are the folders (or files) that hold production code; none means all of `root`.
pub fn find_files(root: &Path, language: Language, sources: &[String], patterns: &[String]) -> Result<Vec<String>, String> {
    let mut include: Vec<String> = patterns.iter().filter(|p| !p.starts_with('!')).cloned().collect();
    if include.is_empty() {
        include.push("**/*".to_string());
    }

    let mut exclude: Vec<String> = language.default_exclude().iter().map(|p| p.to_string()).collect();
    exclude.extend(patterns.iter().filter_map(|p| p.strip_prefix('!')).map(str::to_string));
    let (include, exclude) = (glob_set(&include)?, glob_set(&exclude)?);

    let mut found = BTreeSet::new();
    let starts = if sources.is_empty() { vec![root.to_path_buf()] } else { sources.iter().map(|s| root.join(s)).collect() };
    for start in starts {
        let walker = WalkDir::new(start)
            .into_iter()
            .filter_entry(|e| e.depth() == 0 || !e.file_type().is_dir() || !SKIPPED_FOLDERS.iter().any(|f| e.file_name() == *f));
        for entry in walker.filter_map(Result::ok).filter(|e| e.file_type().is_file()) {
            let Ok(relative) = entry.path().strip_prefix(root) else {
                continue;
            };
            let relative = relative
                .components()
                .filter(|c| !matches!(c, Component::CurDir))
                .map(|c| c.as_os_str().to_string_lossy())
                .collect::<Vec<_>>()
                .join("/");
            let known = relative.rsplit_once('.').is_some_and(|(_, extension)| language.extensions().contains(&extension));
            if known && include.is_match(&relative) && !exclude.is_match(&relative) {
                found.insert(relative);
            }
        }
    }

    Ok(found.into_iter().collect())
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
    /// Runs once per process, so each run needs a fresh process.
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
    pub warnings: Vec<String>,
}

pub fn analyze_project(root: &Path, language: Language, files: &[String], exclude_mutators: &[String]) -> Project {
    let enabled = |id: &str| !exclude_mutators.iter().any(|p| mutators::matches(p, id));
    let descriptions: BTreeMap<&str, String> = mutators::catalog(language).into_iter().collect();
    let mut project = Project { mutants: Vec::new(), files: Vec::new(), errors: Vec::new(), warnings: Vec::new() };
    for file in files {
        let source = match std::fs::read_to_string(root.join(file)) {
            Ok(source) => source,
            Err(error) if error.kind() == std::io::ErrorKind::InvalidData => {
                project.warnings.push(format!("{file} is not UTF-8 text and is not mutated."));
                continue;
            }
            Err(error) => {
                project.errors.push(format!("{file}: {error}"));
                continue;
            }
        };
        let source = source.strip_prefix('\u{feff}').unwrap_or(&source);

        let analysis = match analyze::analyze(language.of_file(file), source, file, &enabled) {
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
                description: descriptions.get(m.id).cloned().unwrap_or_else(|| m.id.to_string()),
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

        project.files.push(FileAnalysis { path: file.clone(), analysis, first_id });
    }

    project
}

/// Writes the instrumented files under `out` and returns where each mutant sits in them: its id, then the start and end
/// of its code, its site and its member.
pub fn write(project: &Project, out: Option<&Path>, skip: &HashSet<u32>) -> Result<BTreeMap<String, Vec<[usize; 7]>>, String> {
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

            // A file that stays the same keeps its time, so that a build does not compile it again.
            if std::fs::read(&path).ok().as_deref() != Some(instrumented.code.as_bytes()) {
                std::fs::write(&path, &instrumented.code).map_err(|e| format!("{}: {e}", file.path))?;
            }
        }

        placed.insert(
            file.path.clone(),
            instrumented.placed.iter().map(|p| [p.id as usize, p.code.0, p.code.1, p.site.0, p.site.1, p.member.0, p.member.1]).collect(),
        );
    }

    Ok(placed)
}
