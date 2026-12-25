//! Runs the tests of the built programs, each in a process of its own. Environment variables say which mutant is on, or
//! where to count the ones a test reaches.

use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::Duration;

use anyhow::{Context, Result};
use mutate_debug_core::harness::Harness;
use mutate_debug_core::serve::{self, Outcome, Request};
use object::{Object, ObjectSymbol};
use serde::{Deserialize, Serialize};

use crate::process::{Ended, Launch, run};

/// The exit code of a program that reached its hit limit; runtime.ll has it too.
const HIT_LIMIT: i32 = 97;

/// What serve needs to know of a program.
#[derive(Serialize, Deserialize)]
pub struct Plan {
    pub program: PathBuf,
    pub directory: Option<PathBuf>,
    pub harness: Harness,
    pub sanitized: bool,
    /// The mutants, by the value that switches them on.
    pub switches: HashMap<u64, u32>,
    /// The size of the table that counts them: a power of two.
    pub slots: u64,
}

/// The harness of a program, and whether a sanitizer is in it.
pub fn inspect(program: &std::path::Path) -> Result<(Harness, bool)> {
    let bytes = std::fs::read(program)?;
    let file = object::File::parse(&*bytes).with_context(|| format!("{} is not a program", program.display()))?;
    let names: Vec<&str> = file.symbols().filter_map(|s| s.name().ok()).collect();
    let sanitized = names.iter().any(|n| n.contains("__asan_init") || n.contains("__tsan_init"));
    Ok((Harness::detect(names.into_iter()), sanitized))
}

pub struct Runtime {
    pub plans: Vec<Plan>,
    pub directory: PathBuf,
    ids: Vec<HashMap<u32, u64>>,
    tables: AtomicU64,
}

impl Runtime {
    pub fn new(plans: Vec<Plan>, directory: PathBuf) -> Self {
        let ids = plans.iter().map(|p| p.switches.iter().map(|(switch, id)| (*id, *switch)).collect()).collect();
        Self { plans, directory, ids, tables: AtomicU64::new(0) }
    }

    fn launch(
        &self,
        module: usize,
        arguments: &[String],
        variables: &[(&'static str, String)],
        output: bool,
        timeout: Duration,
    ) -> Result<Ended> {
        let plan = &self.plans[module];
        let directory = plan.directory.as_ref().unwrap_or(&self.directory);
        let mut variables = variables.to_vec();
        if plan.directory.is_some() {
            // cargo test sets it, and tests find their files with it.
            variables.push(("CARGO_MANIFEST_DIR", directory.display().to_string()));
        }

        run(&Launch { program: &plan.program, directory, arguments, variables: &variables, limit_memory: !plan.sanitized, output, timeout })
    }
}

impl serve::Runtime for Runtime {
    fn modules(&self) -> usize {
        self.plans.len()
    }

    fn tests(&self, module: usize) -> Result<Vec<String>> {
        let harness = self.plans[module].harness;
        let Some(arguments) = harness.list_arguments() else { return Ok(harness.listed("")) };
        let arguments: Vec<String> = arguments.iter().map(|a| a.to_string()).collect();
        let ended = self.launch(module, &arguments, &[], true, Duration::from_secs(60))?;
        anyhow::ensure!(ended.status.is_some_and(|s| s.success()), "its tests cannot be listed: {}", ended.output);
        Ok(harness.listed(&ended.output))
    }

    fn run(&self, request: &Request) -> Result<Outcome> {
        let plan = &self.plans[request.module];
        let arguments = plan.harness.test_arguments(&request.test);
        if !request.coverage {
            // A program that has no such mutant still runs, as it is.
            let switch = self.ids[request.module].get(&request.mutant).copied().unwrap_or(0);
            let limit = if request.hit_limit == 0 { i64::MAX as u64 } else { request.hit_limit };
            let variables = [("MUTATE_LLVM_MUTANT", switch.to_string()), ("MUTATE_LLVM_LIMIT", limit.to_string())];
            return Ok(outcome(&self.launch(request.module, &arguments, &variables, false, request.timeout())?));
        }

        let name = format!("mutate-llvm-{}-{}", std::process::id(), self.tables.fetch_add(1, Ordering::Relaxed));
        let table = std::env::temp_dir().join(name);
        std::fs::File::create_new(&table)?.set_len(plan.slots * 16)?;
        let variables = [("MUTATE_LLVM_COVERAGE", table.display().to_string()), ("MUTATE_LLVM_SLOTS", plan.slots.to_string())];
        let ended = self.launch(request.module, &arguments, &variables, true, request.timeout());
        let counted = std::fs::read(&table);
        std::fs::remove_file(&table)?;
        let number = |bytes: &[u8]| u64::from_ne_bytes(bytes.try_into().unwrap());
        let mut hits: Vec<(u32, u64)> =
            counted?.chunks_exact(16).filter_map(|slot| Some((*plan.switches.get(&number(&slot[..8]))?, number(&slot[8..])))).collect();
        hits.sort_unstable();
        Ok(Outcome { hits, ..outcome(&ended?) })
    }
}

fn outcome(ended: &Ended) -> Outcome {
    let outcome = match ended.status {
        None => "timeout",
        Some(status) if status.success() => "passed",
        Some(status) if status.code() == Some(HIT_LIMIT) => "hitLimit",
        Some(_) => "failed",
    };
    Outcome { outcome, elapsed: ended.elapsed, hits: Vec::new(), output: ended.output.clone() }
}
