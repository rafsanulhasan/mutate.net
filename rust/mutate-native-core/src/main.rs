//! mutate-native-core: finds the mutants of linked programs, and runs the programs' tests with a mutant's instructions
//! changed in memory, on macOS in a copy. Nothing is compiled.
//!   mutate-native-core instrument --root <dir> --module <program>... [--out <dir>] [--mutate <glob>]... [--exclude-mutator <id>]...
//!       JSON on stdout: { files, mutants, modules, warnings, statistics }. With --out, what serve needs is written there.
//!   mutate-native-core serve --root <dir> --module <file written by instrument>... [--threads <n>]       see serve.rs of mutate-debug-core
//!   mutate-native-core list-mutators

mod analyze;
mod arm64;
mod dsym;
mod image;
mod insn;
mod mutators;
mod pdb;
mod process;
#[cfg(any(target_os = "macos", all(test, target_os = "linux")))]
mod process_copy;
#[cfg(all(target_os = "linux", any(target_arch = "x86_64", target_arch = "aarch64")))]
mod process_linux;
#[cfg(not(any(
    all(any(target_os = "linux", target_os = "macos"), any(target_arch = "x86_64", target_arch = "aarch64")),
    all(windows, target_arch = "x86_64")
)))]
mod process_unsupported;
#[cfg(all(windows, target_arch = "x86_64"))]
mod process_windows;
mod serve;
#[cfg(any(target_os = "macos", all(test, target_os = "linux")))]
mod sign;
mod x64;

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
            "--root" => options.root = Some(std::path::absolute(value()?)?),
            "--out" => options.out = Some(value()?.into()),
            "--module" => options.modules.push(std::path::absolute(value()?)?),
            "--mutate" => options.mutate.push(value()?),
            "--exclude-mutator" => options.exclude_mutators.push(value()?),
            "--threads" => options.threads = Some(value()?.parse().context("--threads needs a number")?),
            other => bail!("Unknown option {other}"),
        }
    }

    if options.modules.is_empty() {
        bail!("--module is required");
    }

    Ok(options)
}

fn instrument(options: Options) -> Result<serde_json::Value> {
    process::check()?;
    let root = options.root.context("--root is required")?;
    let images = options
        .modules
        .iter()
        .map(|path| image::Image::read(path).with_context(|| path.display().to_string()))
        .collect::<Result<Vec<_>>>()?;
    for (path, image) in options.modules.iter().zip(&images) {
        if image.system != std::env::consts::OS || insn::Processor::HERE != Some(image.processor) {
            let system = match image.system {
                "windows" => "Windows",
                "macos" => "macOS",
                _ => "Linux",
            };
            bail!("{} is for {system} on {}, which this machine cannot run", path.display(), image.processor.name());
        }
    }

    let files = Files::new(&normalize(&root), &options.mutate)?;
    let analysis = analyze::analyze(&images, &files, &options.exclude_mutators)?;
    let mut written = Vec::new();
    if let Some(out) = &options.out {
        std::fs::create_dir_all(out)?;
        for (i, ((program, image), mutants)) in options.modules.into_iter().zip(images).zip(analysis.patches).enumerate() {
            let path = out.join(format!("{i}.json"));
            let functions = image.functions_around(mutants.values().flatten().map(|p: &insn::Patch| p.address));
            let plan = serve::Plan { program, entry: image.entry, harness: image.harness, sanitized: image.sanitized, functions, mutants };
            std::fs::write(&path, serde_json::to_vec(&plan)?)?;
            written.push(path);
        }
    }

    Ok(serde_json::json!({
        "files": analysis.files, "mutants": analysis.mutants, "modules": written, "warnings": analysis.warnings, "statistics": analysis.statistics,
    }))
}

fn run(args: &[String]) -> Result<()> {
    let Some((command, rest)) = args.split_first() else {
        bail!("Usage: mutate-native-core instrument|serve|list-mutators --root <dir> --module <program>...")
    };
    match command.as_str() {
        "instrument" => println!("{}", instrument(parse_args(rest)?)?),
        "serve" => {
            let options = parse_args(rest)?;
            let directory = options.root.context("--root is required")?;
            let read = |path: &PathBuf| -> Result<serve::Plan> { Ok(serde_json::from_slice(&std::fs::read(path)?)?) };
            let plans = options.modules.iter().map(|m| read(m).with_context(|| m.display().to_string())).collect::<Result<_>>()?;
            let threads = options.threads.unwrap_or_else(|| std::thread::available_parallelism().map_or(4, |n| n.get()));
            let served = mutate_debug_core::serve::serve(serve::Runtime { plans, directory }, threads);
            process::finish();
            served?;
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
