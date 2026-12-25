//! Runs the project's build with the compilers of compiler.rs in place of its own, and collects what they recorded.

use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet};
use std::os::unix::fs::PermissionsExt;
use std::path::{Path, PathBuf};
use std::process::Command;

use anyhow::{Context, Result, bail, ensure};
use mutate_debug_core::files::{Files, Sources};
use mutate_debug_core::harness::Harness;
use mutate_debug_core::mutants::{Candidate, Mutant, matches, number};
use sha2::{Digest, Sha256};

use crate::compiler;
use crate::mutators::CATALOG;
use crate::serve::{Plan, inspect};
use crate::units::{Program, Records, Unit, is_current};

/// How much of a failed build's output is shown.
const OUTPUT_SHOWN: usize = 4000;

pub struct Settings<'a> {
    pub root: &'a Path,
    /// The folder for the records and the project's cargo output, which stays between runs with the same command.
    pub out: PathBuf,
    pub command: &'a str,
    /// Which of the linked programs to run, as globs.
    pub programs: &'a [String],
    pub exclude_mutators: &'a [String],
}

#[derive(Default)]
pub struct Built {
    pub files: Vec<String>,
    pub mutants: Vec<Mutant>,
    pub plans: Vec<Plan>,
    pub warnings: Vec<String>,
}

pub fn build(settings: &Settings, files: &Files) -> Result<Built> {
    let records = Records(settings.out.join("records"));
    run(settings, &records)?;
    let (current, stale): (Vec<Unit>, Vec<Unit>) = records.units()?.into_iter().partition(|u| is_current(u, settings.root));
    let programs = choose(records.programs()?, settings)?;
    let mut built = Built::default();
    if current.iter().all(|u| u.sites.is_empty()) {
        built.warnings.push(if stale.is_empty() {
            "No file of the project was compiled with clang or cargo. Give the command that builds the tests from the start, such as make -B, in a build folder of its own.".to_string()
        } else {
            "The build did not compile the changed files again. Give a command that does, such as make -B.".to_string()
        });
    }

    let (mutants, switches) = collect(&current, settings, files, &mut built)?;
    // The table has room for switches that no mutant has as well.
    let all: HashSet<u64> = current.iter().chain(&stale).flat_map(|u| &u.sites).map(|s| s.switch).collect();
    let slots = (all.len() as u64 * 4).next_power_of_two().max(4096);
    for program in programs {
        let (harness, sanitized) = inspect(&program.path)?;
        built.plans.push(Plan {
            program: program.path,
            directory: program.directory,
            harness,
            sanitized,
            switches: switches.clone(),
            slots,
        });
    }

    built.mutants = mutants;
    Ok(built)
}

/// The mutants of all files, and the number of each by its switch.
fn collect(units: &[Unit], settings: &Settings, files: &Files, built: &mut Built) -> Result<(Vec<Mutant>, HashMap<u64, u32>)> {
    let own: HashSet<&String> = units.iter().flat_map(|u| &u.functions).collect();
    let ids: HashMap<&str, &'static str> = CATALOG.iter().map(|(id, _)| (*id, *id)).collect();
    let mut sources = Sources::default();
    let mut found = Vec::new();
    // The same file compiled into two programs has the same mutants twice.
    for site in units.iter().flat_map(|u| &u.sites) {
        let excluded = settings.exclude_mutators.iter().any(|p| matches(p, &site.mutator));
        if excluded || files.relative(Path::new(&site.path)).is_none() || site.function.as_ref().is_some_and(|f| !own.contains(f)) {
            continue;
        }

        sources.load(files, &[Some(site.path.clone())]);
        let mutator = ids.get(site.mutator.as_str()).with_context(|| format!("unknown mutator {}", site.mutator))?;
        let candidate = Candidate {
            mutator,
            token_start: site.start,
            token_end: site.end,
            replacement_text: site.replacement.clone(),
            description: site.description.clone(),
        };
        found.push((site.path.clone(), candidate, site.switch));
    }

    let mut switches = HashMap::new();
    let mut mutants = Vec::new();
    for (mutant, places) in number(found, &sources) {
        switches.extend(places.into_iter().map(|switch| (switch, mutant.id)));
        mutants.push(mutant);
    }

    built.files = sources.names();
    Ok((mutants, switches))
}

/// The programs with the tests: those the user names, else those the build made to run tests, else the only one.
fn choose(programs: Vec<Program>, settings: &Settings) -> Result<Vec<Program>> {
    let path = |p: &Program| p.path.strip_prefix(settings.root).unwrap_or(&p.path).display().to_string();
    let list =
        |programs: &[Program]| programs.iter().map(|p| format!("\n  {}", path(p))).collect::<BTreeSet<_>>().into_iter().collect::<String>();
    ensure!(!programs.is_empty(), "The build linked no program. Give the command that builds the tests, such as cargo test --no-run.");
    if !settings.programs.is_empty() {
        let mut chosen: BTreeMap<PathBuf, Program> = BTreeMap::new();
        for pattern in settings.programs {
            let pattern = settings.root.join(pattern);
            let glob = globset::GlobBuilder::new(&pattern.to_string_lossy()).literal_separator(true).build()?.compile_matcher();
            let matching: Vec<&Program> = programs.iter().filter(|p| glob.is_match(&p.path)).collect();
            ensure!(!matching.is_empty(), "The build linked no program {}. It linked:{}", pattern.display(), list(&programs));
            chosen.extend(matching.into_iter().map(|p| (p.path.clone(), p.clone())));
        }

        return Ok(chosen.into_values().collect());
    }

    let is_test = |p: &Program| p.is_test || inspect(&p.path).is_ok_and(|(harness, _)| harness != Harness::Program);
    let (tests, others): (Vec<_>, Vec<_>) = programs.into_iter().partition(is_test);
    match others.len() {
        _ if !tests.is_empty() => Ok(tests),
        1 => Ok(others),
        _ => bail!("The build linked several programs. Name the ones that run the tests with --llvm-program:{}", list(&others)),
    }
}

/// Finds a compiler in the folders of PATH, or at the path the user's own variable gives.
fn find(variable: &str, name: &str) -> Option<PathBuf> {
    let name = std::env::var(variable).ok().filter(|v| !v.trim().is_empty()).unwrap_or_else(|| name.to_string());
    if name.contains('/') {
        return Path::new(&name).is_file().then(|| name.into());
    }

    std::env::split_paths(&std::env::var_os("PATH")?).map(|folder| folder.join(&name)).find(|p| p.is_file())
}

fn run(settings: &Settings, records: &Records) -> Result<()> {
    let engine = std::env::current_exe()?;
    let script = |path: PathBuf, command: &str| -> Result<PathBuf> {
        std::fs::create_dir_all(path.parent().unwrap())?;
        let text = format!("#!/bin/sh\nexec '{}' {command} \"$@\"\n", engine.display().to_string().replace('\'', "'\\''"));
        // A build system may compile again when its compiler is newer.
        if std::fs::read_to_string(&path).ok().as_ref() != Some(&text) {
            std::fs::write(&path, text)?;
            std::fs::set_permissions(&path, std::fs::Permissions::from_mode(0o755))?;
        }

        Ok(path)
    };

    // Crates compiled by another version of the engine are not used again.
    let version = Sha256::digest(std::fs::read(&engine)?)[..6].iter().map(|b| format!("{b:02x}")).collect::<String>();
    let target = settings.out.join(format!("cargo-{version}"));
    for entry in std::fs::read_dir(&settings.out).into_iter().flatten().flatten() {
        if entry.file_name().to_string_lossy().starts_with("cargo-") && entry.path() != target {
            std::fs::remove_dir_all(entry.path())?;
        }
    }

    let mut command = Command::new("/bin/sh");
    command
        .args(["-c", settings.command])
        .current_dir(settings.root)
        .env(compiler::ROOT, settings.root)
        .env(compiler::RECORDS, &records.0)
        .env("RUSTC_WORKSPACE_WRAPPER", script(settings.out.join("bin/rustc"), "rustc")?)
        .env("CARGO_TARGET_DIR", &target)
        .env("CARGO_INCREMENTAL", "0");
    for profile in ["DEV", "TEST", "RELEASE", "BENCH"] {
        command.env(format!("CARGO_PROFILE_{profile}_LTO"), "off");
    }

    script(records.0.join("link/cc"), "link")?;
    if let (Some(c), Some(cxx)) = (find("CC", "clang"), find("CXX", "clang++")) {
        let folder = settings.out.join("bin/clang");
        for name in ["clang", "cc", "gcc"] {
            script(folder.join(name), "cc")?;
        }

        for name in ["clang++", "c++", "g++"] {
            script(folder.join(name), "c++")?;
        }

        let path = std::env::var_os("PATH").unwrap_or_default();
        command
            .env(compiler::REAL_CC, c)
            .env(compiler::REAL_CXX, cxx)
            .env("CC", folder.join("clang"))
            .env("CXX", folder.join("clang++"))
            .env("PATH", std::env::join_paths(std::iter::once(folder).chain(std::env::split_paths(&path)))?);
    }

    let output = command.output()?;
    if !output.status.success() {
        let text = format!("{}{}", String::from_utf8_lossy(&output.stdout), String::from_utf8_lossy(&output.stderr));
        let from = text.ceil_char_boundary(text.len().saturating_sub(OUTPUT_SHOWN));
        bail!("The build failed ({}): {}\n{}", settings.command, output.status, text[from..].trim());
    }

    Ok(())
}
