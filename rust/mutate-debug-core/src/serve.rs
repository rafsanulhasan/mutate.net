//! The requests that every engine for compiled code answers.
//!
//! A request is a line of JSON on stdin, and its answer a line on stdout, in any order:
//!   {"id":1,"op":"list","module":0}                                    -> {"id":1,"tests":["a","b"]}
//!   {"id":2,"op":"run","module":0,"test":"a","mutant":7,"hitLimit":100,"timeoutMs":5000}
//!                                                                      -> {"id":2,"outcome":"passed","ms":0.4}
//! A run with "coverage" has no mutant, and answers with "hits": [[mutant, count], ...] and "output". Outcomes: passed,
//! failed, timeout, hitLimit.

use std::io::{BufRead, Write};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use anyhow::{Context, Result, bail, ensure};
use serde::Deserialize;

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Request {
    id: u64,
    op: String,
    pub module: usize,
    #[serde(default)]
    pub test: String,
    #[serde(default)]
    pub mutant: u32,
    #[serde(default)]
    pub hit_limit: u64,
    #[serde(default)]
    timeout_ms: u64,
    #[serde(default)]
    pub coverage: bool,
}

impl Request {
    pub fn timeout(&self) -> Duration {
        Duration::from_millis(self.timeout_ms.max(1))
    }
}

#[derive(Default)]
pub struct Outcome {
    pub outcome: &'static str,
    pub elapsed: Duration,
    /// Of a coverage run: the mutants it reached, and how often.
    pub hits: Vec<(u32, u64)>,
    /// Of a coverage run: what the test printed.
    pub output: String,
}

pub trait Runtime: Send + Sync + 'static {
    /// How many modules or programs there are.
    fn modules(&self) -> usize;
    fn tests(&self, module: usize) -> Result<Vec<String>>;
    fn run(&self, request: &Request) -> Result<Outcome>;
}

/// Answers requests until stdin ends. A request is worked on by one thread from start to end.
pub fn serve(runtime: impl Runtime, threads: usize) -> Result<()> {
    let runtime = Arc::new(runtime);
    let (sender, receiver) = std::sync::mpsc::channel::<Request>();
    let receiver = Arc::new(Mutex::new(receiver));
    let workers: Vec<_> = (0..threads)
        .map(|_| {
            let (runtime, receiver) = (runtime.clone(), receiver.clone());
            // Room for the 4 MB a WebAssembly module's stack may take.
            std::thread::Builder::new().stack_size(16 << 20).spawn(move || {
                loop {
                    let Ok(request) = receiver.lock().unwrap().recv() else { return };
                    let answer =
                        answer(&*runtime, &request).unwrap_or_else(|e| serde_json::json!({ "id": request.id, "error": format!("{e:#}") }));
                    let mut out = std::io::stdout().lock();
                    let _ = writeln!(out, "{answer}").and_then(|()| out.flush());
                }
            })
        })
        .collect::<std::io::Result<_>>()?;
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

fn answer(runtime: &impl Runtime, request: &Request) -> Result<serde_json::Value> {
    ensure!(request.module < runtime.modules(), "there is no module {}", request.module);
    match request.op.as_str() {
        "list" => Ok(serde_json::json!({ "id": request.id, "tests": runtime.tests(request.module)? })),
        "run" => {
            let outcome = runtime.run(request)?;
            let mut answer =
                serde_json::json!({ "id": request.id, "outcome": outcome.outcome, "ms": outcome.elapsed.as_secs_f64() * 1000.0 });
            if request.coverage {
                answer["hits"] = serde_json::to_value(&outcome.hits)?;
                answer["output"] = outcome.output.into();
            }

            Ok(answer)
        }
        other => bail!("unknown request {other}"),
    }
}
