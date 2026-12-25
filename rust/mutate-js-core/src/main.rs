//! mutate-js-core: the Rust engine for JavaScript/TypeScript. It finds and numbers mutants and writes the
//! instrumented code; the Node drivers (Vitest, Jest) run the tests.
//!   mutate-js-core instrument --root <dir> [--mutate <glob>]... [--exclude-mutator <id>]... [--emit-code]
//!       JSON on stdout: { files, mutants, errors }, plus code: { <file>: <instrumented code> } with --emit-code.
//!       --files-stdin reads the files to mutate (relative paths, one per line) from stdin instead of finding them.
//!   mutate-js-core place <file> [--root <dir>]       instrumented code of one file, numbered from 1, on stdout
//!   mutate-js-core list-mutators

mod analyze;
mod mutators;
mod place;
mod project;
mod regex;
mod rxjs;
mod stats;
mod store;

#[global_allocator]
static ALLOCATOR: stats::Counting = stats::Counting;

use std::collections::BTreeMap;
use std::io::Write;
use std::path::PathBuf;
use std::process::ExitCode;

#[derive(Default)]
struct Options {
    root: Option<PathBuf>,
    mutate: Vec<String>,
    exclude_mutators: Vec<String>,
    emit_code: bool,
    files_stdin: bool,
    positional: Vec<String>,
}

fn parse_args(args: &[String]) -> Result<Options, String> {
    let mut options = Options::default();
    let mut i = 0;
    while i < args.len() {
        let arg = args[i].as_str();
        let mut value = || {
            i += 1;
            args.get(i).cloned().ok_or_else(|| format!("{arg} needs a value"))
        };
        match arg {
            "--root" => options.root = Some(PathBuf::from(value()?)),
            "--mutate" => options.mutate.push(value()?),
            "--exclude-mutator" => options.exclude_mutators.push(value()?),
            "--emit-code" => options.emit_code = true,
            "--files-stdin" => options.files_stdin = true,
            other if other.starts_with("--") => return Err(format!("Unknown option {other}")),
            other => options.positional.push(other.to_string()),
        }
        i += 1;
    }

    Ok(options)
}

fn run(args: &[String]) -> Result<(), String> {
    let Some((command, rest)) = args.split_first() else {
        return Err("Usage: mutate-js-core instrument|place|list-mutators --root <dir> [--mutate <glob>]...".into());
    };
    let options = parse_args(rest)?;
    let mut stdout = std::io::stdout().lock();
    match command.as_str() {
        "instrument" => {
            let mut stats = stats::Stats::new();
            let root = options.root.ok_or("--root is required")?;
            let root = std::path::absolute(&root).map_err(|e| e.to_string())?;
            let files = if options.files_stdin {
                // The caller found the files (relative paths, one per line).
                let mut list = String::new();
                std::io::Read::read_to_string(&mut std::io::stdin(), &mut list).map_err(|e| e.to_string())?;
                list.lines().map(str::trim).filter(|l| !l.is_empty()).map(str::to_string).collect()
            } else {
                project::find_files(&root, &options.mutate)?
            };
            stats.phase("find-files");
            let project = project::analyze_project(&root, &files, &options.exclude_mutators);
            stats.phase("analyze");
            let mut output = serde_json::json!({ "files": files, "mutants": project.mutants, "errors": project.errors });
            if options.emit_code {
                let code: BTreeMap<&str, String> = project.files.iter().map(|f| (f.path.as_str(), project::instrument_file(f))).collect();
                stats.phase("place");
                output["code"] = serde_json::to_value(code).map_err(|e| e.to_string())?;
            }

            serde_json::to_writer(&mut stdout, &output).map_err(|e| e.to_string())?;
            stats.phase("write-json");
            stats.finish();
        }
        "place" => {
            let file = options.positional.first().ok_or("place needs a file")?;
            let root = options.root.unwrap_or_else(|| PathBuf::from("."));
            let project = project::analyze_project(&root, std::slice::from_ref(file), &options.exclude_mutators);
            if let Some(error) = project.errors.first() {
                return Err(error.clone());
            }

            stdout.write_all(project::instrument_file(&project.files[0]).as_bytes()).map_err(|e| e.to_string())?;
        }
        "list-mutators" => {
            for (id, description) in mutators::catalog() {
                writeln!(stdout, "{id}\t{description}").map_err(|e| e.to_string())?;
            }
        }
        other => return Err(format!("Unknown command {other}. Use instrument, place or list-mutators.")),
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
