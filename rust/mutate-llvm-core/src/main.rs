//! mutate-llvm-core: joins a project's own build and puts every mutant into the LLVM IR of its files, each behind a
//! switch, before the compiler optimizes them. Then runs the tests with one mutant on at a time.
//!   mutate-llvm-core instrument --root <dir> --out <dir> --build <command> [--program <glob>]... [--mutate <glob>]... [--exclude-mutator <id>]...
//!       JSON on stdout: { files, mutants, modules, programs, warnings }. What serve needs is written to --out, one
//!       file for each program.
//!   mutate-llvm-core serve --root <dir> --module <file written by instrument>... [--threads <n>]       see serve.rs of mutate-debug-core
//!   mutate-llvm-core list-mutators
//!   mutate-llvm-core cc|c++|rustc|link <arguments>       takes the place of a compiler during the build

#![cfg_attr(not(unix), allow(dead_code))]

#[cfg(unix)]
mod build;
#[cfg(unix)]
mod compiler;
mod ir;
mod mutators;
mod place;
#[cfg(unix)]
mod process;
#[cfg(unix)]
mod serve;
mod units;

use std::process::ExitCode;

use anyhow::{Result, bail};

#[cfg(unix)]
mod commands {
    use std::path::PathBuf;

    use anyhow::{Context, Result, bail};
    use mutate_debug_core::debug::normalize;
    use mutate_debug_core::files::Files;

    use crate::{build, serve};

    #[derive(Default)]
    pub struct Options {
        root: Option<PathBuf>,
        out: Option<PathBuf>,
        build: Option<String>,
        programs: Vec<String>,
        modules: Vec<PathBuf>,
        mutate: Vec<String>,
        exclude_mutators: Vec<String>,
        threads: Option<usize>,
    }

    impl Options {
        pub fn parse(args: &[String]) -> Result<Self> {
            let mut options = Options::default();
            let mut args = args.iter();
            while let Some(arg) = args.next() {
                let mut value = || args.next().cloned().with_context(|| format!("{arg} needs a value"));
                match arg.as_str() {
                    "--root" => options.root = Some(normalize(&std::path::absolute(value()?)?)),
                    "--out" => options.out = Some(std::path::absolute(value()?)?),
                    "--build" => options.build = Some(value()?),
                    "--program" => options.programs.push(value()?),
                    "--module" => options.modules.push(value()?.into()),
                    "--mutate" => options.mutate.push(value()?),
                    "--exclude-mutator" => options.exclude_mutators.push(value()?),
                    "--threads" => options.threads = Some(value()?.parse().context("--threads needs a number")?),
                    other => bail!("Unknown option {other}"),
                }
            }

            Ok(options)
        }
    }

    pub fn instrument(options: Options) -> Result<serde_json::Value> {
        let root = options.root.context("--root is required")?;
        let out = options.out.context("--out is required")?;
        std::fs::create_dir_all(&out)?;
        let command = options.build.context("--build is required")?;
        let settings = build::Settings {
            root: &root,
            out: out.join(crate::units::hash(&command)),
            command: &command,
            programs: &options.programs,
            exclude_mutators: &options.exclude_mutators,
        };
        let built = build::build(&settings, &Files::new(&root, &options.mutate)?)?;
        let mut written = Vec::new();
        for (i, plan) in built.plans.iter().enumerate() {
            let path = out.join(format!("{i}.json"));
            std::fs::write(&path, serde_json::to_vec(plan)?)?;
            written.push(path);
        }

        let programs: Vec<_> = built.plans.iter().map(|p| &p.program).collect();
        Ok(serde_json::json!({
            "files": built.files, "mutants": built.mutants, "modules": written, "programs": programs, "warnings": built.warnings,
        }))
    }

    pub fn serve(options: Options) -> Result<()> {
        let directory = options.root.context("--root is required")?;
        let read = |path: &PathBuf| -> Result<serve::Plan> { Ok(serde_json::from_slice(&std::fs::read(path)?)?) };
        let plans = options.modules.iter().map(|m| read(m).with_context(|| m.display().to_string())).collect::<Result<_>>()?;
        let threads = options.threads.unwrap_or_else(|| std::thread::available_parallelism().map_or(4, |n| n.get()));
        mutate_debug_core::serve::serve(serve::Runtime::new(plans, directory), threads)
    }
}

fn run(args: &[String]) -> Result<ExitCode> {
    let Some((command, rest)) = args.split_first() else { bail!("Usage: mutate-llvm-core instrument|serve|list-mutators ...") };
    match command.as_str() {
        "list-mutators" => mutators::CATALOG.iter().for_each(|(id, description)| println!("{id}\t{description}")),
        #[cfg(unix)]
        "instrument" => println!("{}", commands::instrument(commands::Options::parse(rest)?)?),
        #[cfg(unix)]
        "serve" => commands::serve(commands::Options::parse(rest)?)?,
        #[cfg(unix)]
        "cc" => return compiler::clang(compiler::REAL_CC, rest.to_vec()),
        #[cfg(unix)]
        "c++" => return compiler::clang(compiler::REAL_CXX, rest.to_vec()),
        #[cfg(unix)]
        "rustc" => return compiler::rustc(rest.to_vec()),
        #[cfg(unix)]
        "link" => return compiler::link(rest.to_vec()),
        #[cfg(not(unix))]
        "instrument" | "serve" => bail!("LLVM IR can be mutated on Linux and macOS only for now ({} arguments given)", rest.len()),
        other => bail!("Unknown command {other}. Use instrument, serve or list-mutators."),
    }

    Ok(ExitCode::SUCCESS)
}

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match run(&args) {
        Ok(code) => code,
        Err(error) => {
            eprintln!("{error:#}");
            ExitCode::from(2)
        }
    }
}
