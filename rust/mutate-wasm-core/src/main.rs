//! mutate-wasm-core: finds the mutants of WebAssembly modules, writes them all into the modules behind a run-time
//! switch, and runs the modules' tests against them in an embedded runtime.
//!   mutate-wasm-core instrument --root <dir> --module <file.wasm>... [--out <dir>] [--mutate <glob>]... [--exclude-mutator <id>]...
//!       JSON on stdout: { files, mutants, modules, warnings, statistics }. With --out, the mutated modules are written there.
//!   mutate-wasm-core serve --root <dir> --module <mutated.wasm>... [--threads <n>]       see serve.rs of mutate-debug-core
//!   mutate-wasm-core list-mutators

mod analyze;
mod module;
mod mutators;
mod place;
mod serve;

use std::path::PathBuf;
use std::process::ExitCode;

use anyhow::{Context, Result, bail};
use mutate_debug_core::debug::normalize;
use mutate_debug_core::files::Files;

#[derive(Default)]
struct Options {
    root: Option<PathBuf>,
    out: Option<PathBuf>,
    modules: Vec<PathBuf>,
    mutate: Vec<String>,
    exclude_mutators: Vec<String>,
    threads: Option<usize>,
}

fn parse_args(args: &[String]) -> Result<Options> {
    let mut options = Options::default();
    let mut args = args.iter();
    while let Some(arg) = args.next() {
        let mut value = || args.next().cloned().with_context(|| format!("{arg} needs a value"));
        match arg.as_str() {
            "--root" => options.root = Some(value()?.into()),
            "--out" => options.out = Some(value()?.into()),
            "--module" => options.modules.push(value()?.into()),
            "--mutate" => options.mutate.push(value()?),
            "--exclude-mutator" => options.exclude_mutators.push(value()?),
            "--threads" => options.threads = Some(value()?.parse().context("--threads needs a number")?),
            other => bail!("Unknown option {other}"),
        }
    }

    Ok(options)
}

fn read(options: &Options) -> Result<Vec<Vec<u8>>> {
    if options.modules.is_empty() {
        bail!("--module is required");
    }

    options.modules.iter().map(|m| std::fs::read(m).with_context(|| m.display().to_string())).collect()
}

fn instrument(options: &Options) -> Result<serde_json::Value> {
    let root = std::path::absolute(options.root.as_ref().context("--root is required")?)?;
    let mut modules = Vec::new();
    for (path, bytes) in options.modules.iter().zip(read(options)?) {
        modules.push(module::Module::read(&bytes).with_context(|| path.display().to_string())?);
    }

    let files = Files::new(&normalize(&root), &options.mutate)?;
    let analysis = analyze::analyze(&modules, &files, &options.exclude_mutators)?;
    let mut written = Vec::new();
    if let Some(out) = &options.out {
        std::fs::create_dir_all(out)?;
        for (i, (module, sites)) in modules.iter().zip(&analysis.sites).enumerate() {
            let path = out.join(format!("{i}.wasm"));
            std::fs::write(&path, place::place(module, sites, analysis.mutants.len())?)?;
            written.push(path);
        }
    }

    Ok(serde_json::json!({
        "files": analysis.files, "mutants": analysis.mutants, "modules": written, "warnings": analysis.warnings, "statistics": analysis.statistics,
    }))
}

fn run(args: &[String]) -> Result<()> {
    let Some((command, rest)) = args.split_first() else {
        bail!("Usage: mutate-wasm-core instrument|serve|list-mutators --root <dir> --module <file.wasm>...")
    };
    match command.as_str() {
        "instrument" => println!("{}", instrument(&parse_args(rest)?)?),
        "serve" => {
            let options = parse_args(rest)?;
            let root = options.root.clone().context("--root is required")?;
            let runtime = serve::Runtime::load(&read(&options)?, &root)?;
            mutate_debug_core::serve::serve(
                runtime,
                options.threads.unwrap_or_else(|| std::thread::available_parallelism().map_or(4, |n| n.get())),
            )?;
        }
        "list-mutators" => mutators::CATALOG.iter().for_each(|(id, description)| println!("{id}\t{description}")),
        other => bail!("Unknown command {other}. Use instrument, serve or list-mutators."),
    }

    Ok(())
}

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match run(&args) {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("{error:#}");
            ExitCode::from(2)
        }
    }
}
