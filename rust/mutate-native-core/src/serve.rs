//! Runs the tests of programs, each test in a process of its own with the mutant's instructions changed.
//!
//! A request is a line of JSON on stdin, and its answer a line on stdout, in any order:
//!   {"id":1,"op":"list","module":0}                                    -> {"id":1,"tests":["a","b"]}
//!   {"id":2,"op":"run","module":0,"test":"a","mutant":7,"timeoutMs":5000}
//!                                                                      -> {"id":2,"outcome":"passed","ms":0.4}
//! A run with "coverage" answers with "hits": [[mutant, 1], ...]: whether a mutant is reached, not how often. So there
//! is no hit limit. Outcomes: passed, failed, timeout.

use std::collections::BTreeMap;
use std::io::{BufRead, Write};
use std::path::PathBuf;
use std::sync::{Arc, Mutex};
use std::time::Duration;

use anyhow::{Context, Result};
use serde::{Deserialize, Serialize};

use crate::image::Harness;
use crate::process::{Ended, Launch, run};
use crate::x64::Patch;

/// A program and the changes that make its mutants.
#[derive(Serialize, Deserialize)]
pub struct Plan {
    pub program: PathBuf,
    pub entry: u64,
    pub harness: Harness,
    pub sanitized: bool,
    pub mutants: BTreeMap<u32, Vec<Patch>>,
}

pub struct Runtime {
    pub plans: Vec<Plan>,
    pub directory: PathBuf,
}

pub struct Outcome {
    pub outcome: &'static str,
    pub elapsed: Duration,
    pub hits: Vec<(u32, u64)>,
    pub output: String,
}

impl Runtime {
    pub fn tests(&self, module: usize) -> Result<Vec<String>> {
        let arguments: &[&str] = match self.plans[module].harness {
            Harness::LibTest => &["--list", "--format", "terse"],
            Harness::GoogleTest => &["--gtest_list_tests"],
            Harness::Go => &["-test.list=."],
            Harness::Program => return Ok(vec!["main".to_string()]),
        };
        let ended = self.launch(module, arguments, &[], &[], Duration::from_secs(60))?;
        anyhow::ensure!(ended.status.is_some_and(|s| s.success()), "its tests cannot be listed: {}", ended.output);
        Ok(listed(self.plans[module].harness, &ended.output))
    }

    /// Runs a test without a mutant to see which ones it reaches.
    pub fn cover(&self, module: usize, test: &str, timeout: Duration) -> Result<Outcome> {
        let plan = &self.plans[module];
        let mut watch: Vec<u64> = plan.mutants.values().flatten().map(|p| p.address).collect();
        watch.sort_unstable();
        watch.dedup();
        let ended = self.test(module, test, &[], &watch, timeout)?;
        let mut outcome = outcome(&ended);
        outcome.hits =
            plan.mutants.iter().filter(|(_, p)| p.iter().any(|p| ended.reached.contains(&p.address))).map(|(id, _)| (*id, 1)).collect();
        outcome.output = ended.output;
        Ok(outcome)
    }

    pub fn run(&self, module: usize, test: &str, mutant: u32, timeout: Duration) -> Result<Outcome> {
        let patches = self.plans[module].mutants.get(&mutant).map_or(&[][..], Vec::as_slice);
        Ok(outcome(&self.test(module, test, patches, &[], timeout)?))
    }

    fn test(&self, module: usize, test: &str, patches: &[Patch], watch: &[u64], timeout: Duration) -> Result<Ended> {
        let arguments: Vec<String> = match self.plans[module].harness {
            Harness::LibTest => vec!["--exact".into(), test.into(), "--test-threads=1".into()],
            Harness::GoogleTest => vec![format!("--gtest_filter={test}")],
            Harness::Go => vec![format!("-test.run=^{test}$")],
            Harness::Program => Vec::new(),
        };
        self.launch(module, &arguments.iter().map(String::as_str).collect::<Vec<_>>(), patches, watch, timeout)
    }

    fn launch(&self, module: usize, arguments: &[&str], patches: &[Patch], watch: &[u64], timeout: Duration) -> Result<Ended> {
        let plan = &self.plans[module];
        run(&Launch {
            program: &plan.program,
            directory: &self.directory,
            arguments: &arguments.iter().map(|a| a.to_string()).collect::<Vec<_>>(),
            patches,
            watch,
            entry: plan.entry,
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
    Outcome { outcome, elapsed: ended.elapsed, hits: Vec::new(), output: String::new() }
}

/// The names in a harness's list of tests.
fn listed(harness: Harness, output: &str) -> Vec<String> {
    match harness {
        Harness::LibTest => output.lines().filter_map(|line| line.strip_suffix(": test")).map(str::to_string).collect(),
        Harness::Go => output
            .lines()
            .filter(|l| l.starts_with("Test") || l.starts_with("Example") || l.starts_with("Fuzz"))
            .map(str::to_string)
            .collect(),
        Harness::GoogleTest => {
            // Suite.
            //   Case  # GetParam() = 1
            let mut suite = "";
            let mut tests = Vec::new();
            for line in output.lines() {
                let name = line.split('#').next().unwrap_or("").trim_end();
                if let Some(case) = name.strip_prefix("  ") {
                    if !suite.is_empty() && !suite.contains("DISABLED_") && !case.contains("DISABLED_") {
                        tests.push(format!("{suite}{case}"));
                    }
                } else {
                    suite = if name.ends_with('.') { name } else { "" };
                }
            }

            tests
        }
        Harness::Program => vec!["main".to_string()],
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Request {
    id: u64,
    op: String,
    module: usize,
    #[serde(default)]
    test: String,
    #[serde(default)]
    mutant: u32,
    #[serde(default)]
    timeout_ms: u64,
    #[serde(default)]
    coverage: bool,
}

pub fn serve(runtime: Runtime, threads: usize) -> Result<()> {
    let runtime = Arc::new(runtime);
    let (sender, receiver) = std::sync::mpsc::channel::<Request>();
    let receiver = Arc::new(Mutex::new(receiver));
    // Only the thread that started a program can watch it and wait for it, so each one looks after its own.
    let workers: Vec<_> = (0..threads)
        .map(|_| {
            let (runtime, receiver) = (runtime.clone(), receiver.clone());
            std::thread::spawn(move || {
                loop {
                    let Ok(request) = receiver.lock().unwrap().recv() else { return };
                    let answer =
                        answer(&runtime, &request).unwrap_or_else(|e| serde_json::json!({ "id": request.id, "error": format!("{e:#}") }));
                    let mut out = std::io::stdout().lock();
                    let _ = writeln!(out, "{answer}").and_then(|()| out.flush());
                }
            })
        })
        .collect();
    for line in std::io::stdin().lock().lines() {
        let line = line?;
        if !line.is_empty() {
            sender.send(serde_json::from_str(&line).context("the request is not understood")?)?;
        }
    }

    drop(sender);
    for worker in workers {
        let _ = worker.join();
    }

    Ok(())
}

fn answer(runtime: &Runtime, request: &Request) -> Result<serde_json::Value> {
    anyhow::ensure!(request.module < runtime.plans.len(), "there is no program {}", request.module);
    let timeout = Duration::from_millis(request.timeout_ms.max(1));
    match (request.op.as_str(), request.coverage) {
        ("list", _) => Ok(serde_json::json!({ "id": request.id, "tests": runtime.tests(request.module)? })),
        ("run", coverage) => {
            let outcome = if coverage {
                runtime.cover(request.module, &request.test, timeout)?
            } else {
                runtime.run(request.module, &request.test, request.mutant, timeout)?
            };
            let mut answer =
                serde_json::json!({ "id": request.id, "outcome": outcome.outcome, "ms": outcome.elapsed.as_secs_f64() * 1000.0 });
            if coverage {
                answer["hits"] = serde_json::to_value(&outcome.hits)?;
                answer["output"] = outcome.output.into();
            }

            Ok(answer)
        }
        (other, _) => anyhow::bail!("unknown request {other}"),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn lists_of_tests_are_read() {
        let google = "Running main() from gtest_main.cc\nMath.\n  Adds\n  DISABLED_Slow\nAll/Param.\n  Works/0  # GetParam() = 1\nDISABLED_Old.\n  Case\n";
        assert_eq!(listed(Harness::GoogleTest, google), ["Math.Adds", "All/Param.Works/0"]);
        assert_eq!(listed(Harness::LibTest, "tests::a: test\nbench: benchmark\n"), ["tests::a"]);
        assert_eq!(listed(Harness::Go, "TestAdd\nBenchmarkAdd\nok  \tcalc\t0.001s\n"), ["TestAdd"]);
    }
}
