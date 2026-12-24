//! Runs the tests of mutated modules in an embedded WebAssembly runtime. Each module is compiled once; every test runs
//! in an instance of its own, which takes well under a millisecond to make, so tests and mutants cannot disturb each other.
//!
//! A request is a line of JSON on stdin, and its answer a line on stdout, in any order:
//!   {"id":1,"op":"list","module":0}                                    -> {"id":1,"tests":["a","b"]}
//!   {"id":2,"op":"run","module":0,"test":"a","mutant":7,"hitLimit":100,"timeoutMs":5000}
//!                                                                      -> {"id":2,"outcome":"passed","ms":0.4}
//! A run with "coverage" answers with "hits": [[mutant, count], ...]. Outcomes: passed, failed, timeout, hitLimit.

use std::io::{BufRead, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use anyhow::{Context, Result};
use serde::Deserialize;
use wasmtime::{Config, Engine, InstancePre, Linker, Module, Store, StoreLimits, StoreLimitsBuilder, Trap, Val};
use wasmtime_wasi::p1::{self, WasiP1Ctx};
use wasmtime_wasi::p2::pipe::MemoryOutputPipe;
use wasmtime_wasi::{FsPerms, I32Exit, WasiCtxBuilder};

use crate::place;

const TICK: Duration = Duration::from_millis(5);
/// Some mutants allocate without end.
const MEMORY_LIMIT: usize = 1 << 30;
const OUTPUT_LIMIT: usize = 64 << 20;

struct State {
    wasi: WasiP1Ctx,
    limits: StoreLimits,
}

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Harness {
    /// Rust's libtest.
    LibTest,
    /// Any other program: one test, which passes when the program exits with 0.
    Program,
}

pub struct Loaded {
    pre: InstancePre<State>,
    pub harness: Harness,
}

pub struct Run<'a> {
    pub test: Option<&'a str>,
    pub mutant: i32,
    pub hit_limit: u64,
    pub timeout: Duration,
    pub capture: bool,
}

#[derive(Default)]
pub struct Outcome {
    pub outcome: &'static str,
    pub elapsed: Duration,
    pub hits: Vec<(u32, u64)>,
    pub output: String,
}

pub struct Runtime {
    engine: Engine,
    pub modules: Vec<Loaded>,
    directory: PathBuf,
    stop: Arc<AtomicBool>,
}

impl Runtime {
    pub fn load(modules: &[Vec<u8>], directory: &Path) -> Result<Self> {
        let mut config = Config::new();
        config.epoch_interruption(true).wasm_multi_memory(true).async_stack_size(8 << 20).max_wasm_stack(4 << 20);
        let engine = Engine::new(&config).map_err(anyhow::Error::from)?;
        let mut linker: Linker<State> = Linker::new(&engine);
        p1::add_to_linker_async(&mut linker, |s: &mut State| &mut s.wasi).map_err(anyhow::Error::from)?;
        let mut loaded = Vec::new();
        for bytes in modules {
            let harness = harness(&crate::module::Module::read(bytes)?);
            let module = Module::new(&engine, bytes).map_err(anyhow::Error::from)?;
            let pre = linker.instantiate_pre(&module).map_err(anyhow::Error::from).context("it needs an import that WASI does not have")?;
            loaded.push(Loaded { pre, harness });
        }

        let stop = Arc::new(AtomicBool::new(false));
        let (ticking, stopped) = (engine.clone(), stop.clone());
        std::thread::spawn(move || {
            while !stopped.load(Ordering::Relaxed) {
                std::thread::sleep(TICK);
                ticking.increment_epoch();
            }
        });
        Ok(Self { engine, modules: loaded, directory: directory.to_path_buf(), stop })
    }

    pub fn tests(&self, module: usize) -> Result<Vec<String>> {
        let arguments: &[&str] = match self.modules[module].harness {
            Harness::LibTest => &["--list", "--format", "terse"],
            Harness::Program => return Ok(vec!["main".to_string()]),
        };
        let run =
            self.execute(module, arguments, &Run { test: None, mutant: 0, hit_limit: 0, timeout: Duration::from_secs(60), capture: true })?;
        anyhow::ensure!(run.outcome == "passed", "its tests cannot be listed: {}", run.output);
        Ok(run.output.lines().filter_map(|line| line.strip_suffix(": test")).map(str::to_string).collect())
    }

    pub fn run(&self, module: usize, run: &Run) -> Result<Outcome> {
        match (self.modules[module].harness, run.test) {
            (Harness::LibTest, Some(test)) => self.execute(module, &["--exact", test], run),
            _ => self.execute(module, &[], run),
        }
    }

    /// Runs the program in an instance of its own. A program that computes gives way at every tick and one that sleeps
    /// is waiting already, so both stop at the time limit.
    fn execute(&self, module: usize, arguments: &[&str], run: &Run) -> Result<Outcome> {
        let output = MemoryOutputPipe::new(OUTPUT_LIMIT);
        let mut wasi = WasiCtxBuilder::new();
        wasi.arg("test").args(arguments);
        if run.capture {
            wasi.stdout(output.clone()).stderr(output.clone());
        }

        // Tests may read the project's files. They cannot write them: tests run at the same time and would meet.
        wasi.preopened_dir(&self.directory, ".", FsPerms::ReadOnly).map_err(anyhow::Error::from)?;
        let limits = StoreLimitsBuilder::new().memory_size(MEMORY_LIMIT).build();
        let mut store = Store::new(&self.engine, State { wasi: wasi.build_p1(), limits });
        store.limiter(|s| &mut s.limits);
        store.set_epoch_deadline(1);
        store.epoch_deadline_async_yield_and_update(1);

        let start = Instant::now();
        let clock = tokio::runtime::Builder::new_current_thread().enable_time().build()?;
        let instance = clock.block_on(self.modules[module].pre.instantiate_async(&mut store)).map_err(anyhow::Error::from)?;
        let global = |store: &mut Store<State>, name: &str| instance.get_global(store, name).with_context(|| format!("{name} is missing"));
        global(&mut store, place::ACTIVE)?.set(&mut store, Val::I32(run.mutant)).map_err(anyhow::Error::from)?;
        global(&mut store, place::LIMIT)?.set(&mut store, Val::I64(run.hit_limit as i64)).map_err(anyhow::Error::from)?;
        let entry = instance
            .get_typed_func::<(), ()>(&mut store, "_start")
            .map_err(anyhow::Error::from)
            .context("it is not a WASI program: it has no _start")?;
        let result = clock.block_on(async { tokio::time::timeout(run.timeout, entry.call_async(&mut store, ())).await });
        let mut outcome = Outcome { outcome: "passed", elapsed: start.elapsed(), ..Default::default() };
        let Ok(result) = result else {
            outcome.outcome = "timeout";
            return Ok(outcome);
        };
        if let Err(error) = result {
            let hits = global(&mut store, place::HITS)?.get(&mut store).i64().unwrap_or(0) as u64;
            outcome.outcome = match (error.downcast_ref::<I32Exit>(), error.downcast_ref::<Trap>()) {
                (Some(I32Exit(0)), _) => "passed",
                (_, Some(Trap::UnreachableCodeReached)) if run.hit_limit > 0 && hits > run.hit_limit => "hitLimit",
                _ => "failed",
            };
            if outcome.outcome == "failed" && run.capture {
                outcome.output = format!("{error:?}\n");
            }
        }

        if run.capture {
            outcome.output = String::from_utf8_lossy(&output.contents()).into_owned() + &outcome.output;
        }

        if run.mutant == -1 {
            let counters = instance.get_memory(&mut store, place::COUNTERS).context("the counters are missing")?;
            outcome.hits = counters
                .data(&store)
                .as_chunks::<8>()
                .0
                .iter()
                .enumerate()
                .map(|(id, count)| (id as u32, u64::from_le_bytes(*count)))
                .filter(|(_, count)| *count > 0)
                .collect();
        }

        Ok(outcome)
    }
}

impl Drop for Runtime {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
    }
}

fn harness(module: &crate::module::Module) -> Harness {
    // Rust's test::test_main..., mangled in the old or the new way, or not.
    if module.names.values().any(|n| n.contains("test_main") && (n.contains("4test") || n.contains("test::"))) {
        Harness::LibTest
    } else {
        Harness::Program
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Request {
    id: u64,
    op: String,
    module: usize,
    test: Option<String>,
    #[serde(default)]
    mutant: i32,
    #[serde(default)]
    hit_limit: u64,
    #[serde(default)]
    timeout_ms: u64,
    #[serde(default)]
    coverage: bool,
}

pub fn serve(runtime: Runtime, threads: usize) -> Result<()> {
    let runtime = Arc::new(runtime);
    let (sender, receiver) = std::sync::mpsc::channel::<Request>();
    let receiver = Arc::new(Mutex::new(receiver));
    let workers: Vec<_> = (0..threads)
        .map(|_| {
            let (runtime, receiver) = (runtime.clone(), receiver.clone());
            // Room for the 4 MB a module's stack may take.
            std::thread::Builder::new().stack_size(16 << 20).spawn(move || {
                loop {
                    let Ok(request) = receiver.lock().unwrap().recv() else { return };
                    let answer =
                        answer(&runtime, &request).unwrap_or_else(|e| serde_json::json!({ "id": request.id, "error": format!("{e:#}") }));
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

fn answer(runtime: &Runtime, request: &Request) -> Result<serde_json::Value> {
    anyhow::ensure!(request.module < runtime.modules.len(), "there is no module {}", request.module);
    match request.op.as_str() {
        "list" => Ok(serde_json::json!({ "id": request.id, "tests": runtime.tests(request.module)? })),
        "run" => {
            let run = Run {
                test: request.test.as_deref(),
                mutant: if request.coverage { -1 } else { request.mutant },
                hit_limit: request.hit_limit,
                timeout: Duration::from_millis(request.timeout_ms.max(1)),
                capture: false,
            };
            let mut outcome = runtime.run(request.module, &run)?;
            if request.coverage && outcome.outcome == "failed" {
                // Again, for its output: a failing test without a mutant has to be explained.
                outcome.output = runtime.run(request.module, &Run { capture: true, ..run })?.output;
            }

            let mut answer =
                serde_json::json!({ "id": request.id, "outcome": outcome.outcome, "ms": outcome.elapsed.as_secs_f64() * 1000.0 });
            if request.coverage {
                answer["hits"] = serde_json::to_value(&outcome.hits)?;
                answer["output"] = outcome.output.into();
            }

            Ok(answer)
        }
        other => anyhow::bail!("unknown request {other}"),
    }
}
