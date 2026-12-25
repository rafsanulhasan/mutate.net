//! Runs the tests of programs, each test in a process of its own with the mutant's instructions changed. A coverage run
//! tells whether a mutant is reached, not how often, so there is no hit limit.

use std::collections::BTreeMap;
use std::path::PathBuf;
use std::time::Duration;

use anyhow::Result;
use mutate_debug_core::harness::Harness;
use mutate_debug_core::serve::{self, Outcome, Request};
use serde::{Deserialize, Serialize};

use crate::insn::Patch;
use crate::process::{Ended, Launch, run};

/// A program and the changes that make its mutants.
#[derive(Serialize, Deserialize)]
pub struct Plan {
    pub program: PathBuf,
    pub entry: u64,
    pub harness: Harness,
    pub sanitized: bool,
    /// Where the functions with mutants start, and those after them, in order.
    pub functions: Vec<u64>,
    pub mutants: BTreeMap<u32, Vec<Patch>>,
}

pub struct Runtime {
    pub plans: Vec<Plan>,
    pub directory: PathBuf,
}

impl serve::Runtime for Runtime {
    fn modules(&self) -> usize {
        self.plans.len()
    }

    fn tests(&self, module: usize) -> Result<Vec<String>> {
        let harness = self.plans[module].harness;
        let Some(arguments) = harness.list_arguments() else { return Ok(harness.listed("")) };
        let arguments: Vec<String> = arguments.iter().map(|a| a.to_string()).collect();
        let ended = self.launch(module, &arguments, &[], &[], Duration::from_secs(60))?;
        anyhow::ensure!(ended.status.is_some_and(|s| s.success()), "its tests cannot be listed: {}", ended.output);
        Ok(harness.listed(&ended.output))
    }

    fn run(&self, request: &Request) -> Result<Outcome> {
        let plan = &self.plans[request.module];
        let arguments = plan.harness.test_arguments(&request.test);
        if !request.coverage {
            let patches = plan.mutants.get(&request.mutant).map_or(&[][..], Vec::as_slice);
            return Ok(outcome(&self.launch(request.module, &arguments, patches, &[], request.timeout())?));
        }

        let mut watch: Vec<u64> = plan.mutants.values().flatten().map(|p| p.address).collect();
        watch.sort_unstable();
        watch.dedup();
        let ended = self.launch(request.module, &arguments, &[], &watch, request.timeout())?;
        let reached = |patches: &[Patch]| patches.iter().any(|p| ended.reached.contains(&p.address));
        let hits = plan.mutants.iter().filter(|(_, patches)| reached(patches)).map(|(id, _)| (*id, 1)).collect();
        Ok(Outcome { hits, ..outcome(&ended) })
    }
}

impl Runtime {
    fn launch(&self, module: usize, arguments: &[String], patches: &[Patch], watch: &[u64], timeout: Duration) -> Result<Ended> {
        let plan = &self.plans[module];
        run(&Launch {
            program: &plan.program,
            directory: &self.directory,
            arguments,
            patches,
            watch,
            entry: plan.entry,
            functions: &plan.functions,
            // Go and the sanitizers set aside far more than they use.
            limit_memory: !plan.sanitized && plan.harness != Harness::Go,
            timeout,
        })
    }
}

fn outcome(ended: &Ended) -> Outcome {
    let outcome = match ended.status {
        None => "timeout",
        Some(status) if status.success() => "passed",
        Some(_) => "failed",
    };
    Outcome { outcome, elapsed: ended.elapsed, hits: Vec::new(), output: ended.output.clone() }
}
