//! mutate-py-core: finds and numbers the mutants of a Python project and writes them all into its sources
//! behind a runtime switch (mutant schemata). The .NET tool runs the tests with pytest per mutant.
//!   mutate-py-core instrument --root <dir> [--out <dir>] [--mutate <glob>]... [--exclude-mutator <id>]...
//!       [--skip <id,id,...>]
//!       JSON on stdout: { files, mutants, errors, placed: { <file>: [[id, start, end], ...] } }. With --out, the
//!       instrumented files are written there (same relative paths); --skip leaves those mutants out.
//!   mutate-py-core files --root <dir> [--mutate <glob>]...
//!       JSON on stdout: the files that can hold mutants
//!   mutate-py-core place <file>       instrumented code of one file, numbered from 1, on stdout
//!   mutate-py-core list-mutators

mod analyze;
mod lines;
mod mutators;
mod place;
mod project;
mod reactive;

use std::collections::HashSet;
use std::io::Write;
use std::path::PathBuf;
use std::process::ExitCode;

#[derive(Default)]
struct Options {
    root: Option<PathBuf>,
    out: Option<PathBuf>,
    mutate: Vec<String>,
    exclude_mutators: Vec<String>,
    skip: HashSet<u32>,
    positional: Vec<String>,
}

fn parse_args(args: &[String]) -> Result<Options, String> {
    let mut options = Options::default();
    let mut i = 0;
    while i < args.len() {
        let arg = args[i].as_str();
        let mut value = || {
            i += 1;
            args.get(i)
                .cloned()
                .ok_or_else(|| format!("{arg} needs a value"))
        };
        match arg {
            "--root" => options.root = Some(PathBuf::from(value()?)),
            "--out" => options.out = Some(PathBuf::from(value()?)),
            "--mutate" => options.mutate.push(value()?),
            "--exclude-mutator" => options.exclude_mutators.push(value()?),
            "--skip" => {
                for id in value()?.split(',').filter(|s| !s.is_empty()) {
                    options.skip.insert(
                        id.trim()
                            .parse()
                            .map_err(|_| format!("--skip: '{id}' is not a mutant id"))?,
                    );
                }
            }
            other if other.starts_with("--") => return Err(format!("Unknown option {other}")),
            other => options.positional.push(other.to_string()),
        }
        i += 1;
    }

    Ok(options)
}

fn run(args: &[String]) -> Result<(), String> {
    let Some((command, rest)) = args.split_first() else {
        return Err(
            "Usage: mutate-py-core instrument|files|place|list-mutators --root <dir> [--out <dir>]"
                .into(),
        );
    };
    let options = parse_args(rest)?;
    let mut stdout = std::io::stdout().lock();
    match command.as_str() {
        "instrument" => {
            let root = options.root.ok_or("--root is required")?;
            let root = std::path::absolute(&root).map_err(|e| e.to_string())?;
            let files = project::find_files(&root, &options.mutate)?;
            let project = project::analyze_project(&root, &files, &options.exclude_mutators);
            let mut errors = project.errors.clone();
            let placed = if errors.is_empty() {
                project::write(&project, options.out.as_deref(), &options.skip).unwrap_or_else(
                    |error| {
                        errors.push(error);
                        Default::default()
                    },
                )
            } else {
                Default::default()
            };
            let output = serde_json::json!({ "files": files, "mutants": project.mutants, "errors": errors, "placed": placed });
            serde_json::to_writer(&mut stdout, &output).map_err(|e| e.to_string())?;
        }
        "files" => {
            let root = options.root.ok_or("--root is required")?;
            let files = project::find_files(&root, &options.mutate)?;
            serde_json::to_writer(&mut stdout, &files).map_err(|e| e.to_string())?;
        }
        "place" => {
            let file = options.positional.first().ok_or("place needs a file")?;
            let root = options.root.unwrap_or_else(|| PathBuf::from("."));
            let project = project::analyze_project(
                &root,
                std::slice::from_ref(file),
                &options.exclude_mutators,
            );
            if let Some(error) = project.errors.first() {
                return Err(error.clone());
            }

            let code =
                place::place(&project.files[0].analysis, &|i| i as u32 + 1, &options.skip).code;
            stdout
                .write_all(code.as_bytes())
                .map_err(|e| e.to_string())?;
        }
        "list-mutators" => {
            for (id, description) in mutators::catalog() {
                writeln!(stdout, "{id}\t{description}").map_err(|e| e.to_string())?;
            }
        }
        other => {
            return Err(format!(
                "Unknown command {other}. Use instrument, files, place or list-mutators."
            ));
        }
    }

    Ok(())
}

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match run(&args) {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("{error}");
            ExitCode::from(2)
        }
    }
}
