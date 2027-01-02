# Benchmarks

How long mutate.net takes, what it allocates and how much CPU and memory it uses, for C#, for
JavaScript/TypeScript (with the Babel engine and with the Rust engine), for Rust, Python, Go, Java, C, C++ and PHP, next to
each language's own mutation tool (Stryker.NET, StrykerJS, cargo-mutants, mutmut, Gremlins, PIT, Mull, Infection) on the same projects.
The README has the summary; this page has every number.

## Test machine

| Part | Spec |
| --- | --- |
| CPU | Intel Core i7-11700K (11th gen), 8 cores / 16 threads, 3.6 GHz base |
| Memory | 80 GB DDR4-3200 (2 x 32 GB + 1 x 16 GB) |
| Storage | NVMe SSDs; the repository and the temp folders are on a WD PC SN740 512 GB |
| Motherboard | MSI MEG Z590 ACE |
| OS | Windows 11 Pro, build 26300; Ubuntu 24.04 under WSL 2 (8 logical processors) for the Linux runs |
| Tools | .NET SDK 11.0.101, Node.js 24.11.1, rustc 1.100.1, Stryker.NET 5.2.0, StrykerJS 10.2.0, cargo-mutants 27.1.0, mutmut 3.10.0, Go 1.27.5, Gremlins 0.9.2 |

Nothing else heavy ran during the measurements, except where a section says so. Absolute times will differ on other machines; the ratios between
tools are the useful part.

## How it was measured

- **Whole runs** go through `bench/Measure-Run.ps1`, which starts the command inside a Windows job object. The job
  counts every process the run starts (test hosts, Node.js workers, MSBuild nodes): **CPU time** is the user plus
  kernel time of all of them, **peak committed memory** comes from the job, and **peak memory (working set)** is the
  sum over all live processes, sampled every 20 ms. **Tool peak memory** is the mutate.net process alone.
- **Phases** come from the tool itself: each phase records its wall time, the tool process's CPU time
  (`Environment.CpuUsage`) and its managed allocations (`GC.GetTotalAllocatedBytes`). Test hosts and Node.js run in
  their own processes, so their CPU and memory show in the whole-run numbers, not in the phase rows.
- **The Rust engine** counts every heap allocation with a counting global allocator and times its phases when
  `MUTATE_STATS` is set. **The Babel engine** is measured by `bench/engine-babel.mjs`, which runs the same phases;
  its allocations are the sum of V8's per-GC allocation figures (`--trace-gc-nvp`), with a full GC at each phase
  boundary (outside the timed span) so every phase's allocations are counted.
- **Identify mutants** is the C# `generate` phase and the JavaScript `analyze` phase: parse, walk the syntax tree
  and decide every mutant. **Build** is placing the mutants and compiling: `place` + `emit` for C#; JavaScript
  needs no build (the test runner loads the instrumented code).
- Each scenario runs once to warm up (disk caches, NuGet, the JIT's on-disk state) and then 5 times; the tables
  show medians. Reproduce with `./bench/Run-Benchmarks.ps1 -Builds`, then
  `node bench/format-results.mjs bench/results/<date>.json`.
- The comparison runs use each tool's defaults (concurrency, coverage analysis). Stryker.NET runs with
  `--test-runner mtp` because the projects use Microsoft.Testing.Platform; StrykerJS with `coverageAnalysis: perTest`
  and no type checker, as mutate.net does not type-check by default (`--ts-checker` turns it on).

Measured 2026-12-19 on 11th Gen Intel(R) Core(TM) i7-11700K @ 3.60GHz (8 cores / 16 threads), 80 GB RAM, Microsoft Windows 11 Pro 10.0.26300.0; .NET SDK 11.0.101, Node.js v24.11.1, rustc 1.100.1 (20ddd0171 2026-11-25). Median of 5 runs after one warm-up run.

## How mutants are counted

- **Mutants are the ones that count in the score:** killed, survived and not covered. A timeout or a hit limit counts as killed once
  [a second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) confirms it. Compile errors, runtime errors and unconfirmed mutants are left out. That is the
  rule since preview9, and [the two samples](#the-two-samples-in-every-language) follow it, for every tool.
- **Every other section is from an older version and follows the older rule,** in which timeouts and hit limits were outside the score, so its totals are lower.
- **Hit limit and timeout differ:** a hit limit is an endless loop, stopped because its code ran far more often than in the
  coverage pass. A timeout is a test that ran past its time limit, such as a deadlock or an await that never completes.
- **The oldest runs, all but those of [the two samples](#the-two-samples-in-every-language) and
  [mutate.net on its own code](#mutatenet-on-its-own-code), are from before hit limits had a count of their own,** so
  their Timeouts hold both. In the older
  tables without a Timeouts column, "Mutants" is every mutant the tool made, timeouts and compile errors included.

## mutate.net on its own code

The whole solution, every project mutated with mutate.net and tested by its own xUnit v3 tests (2026-12-24): **24,109 of 24,279 mutants
killed, 99.3%**, and **the 12 runs took 3 h 24 min**, one project after the other.

| Project | Mutants | Killed | Survived | Score | Timeouts | Hit limits | Compile errors | Runtime errors | Run time | Per mutant run |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Mutate.Core` | 4,589 | 4,575 | 14 | 99.69% | 12 | 77 | 17 | 7 | 6 min 29 s | 0.08 s |
| `Mutate.Mtp` | 2,151 | 2,114 | 37 | 98.28% | 118 | 21 | 13 | 0 | 19 min 37 s | 0.51 s |
| `Mutate.CSharp` | 5,731 | 5,651 | 80 | 98.60% | 2 | 36 | 59 | 0 | 1 h 22 min | 0.88 s |
| `Mutate.FSharp` | 3,033 | 3,030 | 3 | 99.90% | 4 | 16 | 26 | 2 | 26 min 21 s | 0.52 s |
| `Mutate.JavaScript` | 509 | 509 | 0 | 100.00% | 32 | 0 | 0 | 0 | 22 min 43 s | 2.52 s |
| `Mutate.Rust` | 539 | 539 | 0 | 100.00% | 4 | 1 | 5 | 0 | 2 min 55 s | 0.32 s |
| `Mutate.Go` | 454 | 454 | 0 | 100.00% | 8 | 1 | 7 | 0 | 4 min 26 s | 0.57 s |
| `Mutate.Python` | 725 | 725 | 0 | 100.00% | 16 | 1 | 4 | 0 | 8 min 46 s | 0.71 s |
| `Mutate.Cli` | 4,745 | 4,739 | 6 | 99.87% | 17 | 12 | 44 | 0 | 17 min 10 s | 0.22 s |
| `Mutate.Tool` | 12 | 12 | 0 | 100.00% | 1 | 0 | 0 | 0 | 38 s | 2.92 s |
| `Mutate.Dashboard` | 1,364 | 1,363 | 1 | 99.93% | 9 | 13 | 7 | 0 | 2 min 58 s | 0.13 s |
| `Mutate.Runtime` | 427 | 398 | 29 | 93.21% | 26 | 2 | 8 | 4 | 9 min 45 s | 1.27 s |
| **All** | **24,279** | **24,109** | **170** | **99.30%** | 249 | 180 | 190 | 13 | **3 h 24 min** | |

- **How it ran:** a 4 vCPU, 15 GB Linux container, one run per project, no cached results. Run time is the wall time of the whole command,
  with loading, building and the coverage pass. Per mutant run is that time divided by the mutants that ran, timeouts and hit limits included.
- **How exact the times are:** they come from the runs that made the verdicts, not from a benchmark: one run each, without a warm-up, and CPU
  time and memory were not measured. The F# run was repeated on its own to time it, with some other work on the
  machine, and its counts are those of that run. After a full run some files were run again when a test or a file changed;
  the counts are the final ones, and the times are those of the full runs.
- **What was left out:** the slowest end-to-end tests of five projects, which start whole builds. With them a run takes hours to days.
- **No other tool is in this table.** On 2026-12-26 Stryker.NET and Mutato were run on newer code of mutate.net, next to mutate.net itself. On the 16 projects that all
  three could test, Mutato took 180 minutes, mutate.net 457 and Stryker.NET 981. Those tables are in
  [comparison.md](comparison.md#three-tools-on-mutatenets-own-code). The rows named Mutate.Core further down time one project of the
  solution, the core library, next to Stryker.NET.

In the next run, with the code of preview8, 40,509 of 40,726 mutants were killed (99.5%). Of the 217 that were left,
90 are killed since 2026-12-27 and 4 are no longer in the code. Each of the other 123 is in
[self-mutation.md](self-mutation.md), with the reason.

## The two samples in every language

Two applications, the same in every language: a small [Calculator](../samples/Calculator) and a large
[Bank](../samples/Bank), described in [samples/README.md](../samples/README.md). Measured on 2026-12-30 and 31 with a Release build of the final preview9 code (commit 26b5778), every
language and every tool on one cloud container (4 vCPUs, 15 GB, Ubuntu 24.04, .NET SDK 11.0.101, Node.js 22.24, rustc 1.100.1, Go 1.27.5,
Python 3.13 with pytest 9.1, OpenJDK 21 with Maven 3.9, GCC 13.3, PHP 8.3 with PHPUnit 11.5), one run at a time and without cached results.

- **Every time is the median of three runs,** and the range shows the fastest and the slowest. mutate.net and Mutato had a run to warm up first on the Calculator; nothing else had one.
- **One rule for every tool:** a timeout and a hit limit count as killed, as in mutate.net's score. The column next to Killed says how many kills are of that kind.
  "Errors" are compile errors and runtime errors, which are outside the score.
- **Core time per mutant** is wall time × 4 cores ÷ the mutants that ran. It compares tools that make more or fewer mutants, and that use the machine better or worse.
- **Peak memory** adds up all processes of a run and counts memory that they share once (PSS). The tables up to preview8 counted it in every process, so their numbers are higher.
- **The other tools:** Stryker.NET 5.2.0, Mutato 0.9.15, StrykerJS 10.2.0, cargo-mutants 27.1.0, Gremlins 0.9.2, mutmut 3.10.0, PIT 1.24.0 (with pitest-junit5-plugin 1.2.3), Mull 0.40.0
  on clang 18 and Infection 0.35.16 with pcov. cargo-mutants, PIT, Mull and Infection were told to use all 4 cores; the others and mutate.net chose for themselves.
  The Java code was compiled before the run for both tools; the C and C++ tools each built theirs from nothing.
- **Do not compare these times with older copies of this page.** They come from other containers and follow another score rule.

### Calculator, with unit and integration tests

| Project | Tool | Runs | Mutants | Killed | of them by a limit | Survived | No coverage | Score | Errors | Wall time | Range | CPU time | Peak memory | Core time per mutant | mutate.net's speed |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| C# | **mutate.net** | 3 | 604 | 593 | 44 | 11 | 0 | 98.2% | 0 | 20.4 s | 20.2 s to 21.7 s | 61 s | 1.37 GB | 135 ms |  |
| C# | Stryker.NET 5.2.0 | 3 | 371 | 362 | 14 | 9 | 0 | 97.6% | 25 | 4 min 16 s | 4 min 14 s to 4 min 17 s | 692 s | 4.54 GB | 2,758 ms | **12.5×** |
| C# | Mutato 0.9.15 | 3 | 348 | 337 | 4 | 11 | 0 | 96.8% | 0 | 20.9 s | 20.0 s to 22.6 s | 44 s | 1.21 GB | 241 ms | **1.0×** |
| F# | **mutate.net** | 3 | 508 | 490 | 26 | 18 | 0 | 96.5% | 0 | 23.9 s | 23.4 s to 28.0 s | 77 s | 1.04 GB | 188 ms |  |
| F# | Mutato 0.9.15 | 3 | 302 | 286 | 9 | 16 | 0 | 94.7% | 0 | 26.9 s | 26.7 s to 27.6 s | 53 s | 0.93 GB | 357 ms | **1.1×** |
| TypeScript | **mutate.net** | 3 | 721 | 692 | 52 | 29 | 0 | 96.0% | 0 | 33.7 s | 33.4 s to 34.8 s | 119 s | 0.91 GB | 187 ms |  |
| TypeScript | StrykerJS 10.2.0 | 3 | 654 | 623 | 38 | 31 | 0 | 95.3% | 0 | 38.6 s | 36.8 s to 39.4 s | 137 s | 1.71 GB | 236 ms | **1.1×** |
| Rust | **mutate.net** | 3 | 396 | 384 | 16 | 11 | 1 | 97.0% | 5 | 16.4 s | 16.3 s to 16.6 s | 42 s | 0.37 GB | 167 ms |  |
| Rust | cargo-mutants 27.1.0 | 3 | 386 | 374 | 14 | 12 | 0 | 96.9% | 4 | 2 min 24 s | 2 min 23 s to 2 min 28 s | 519 s | 13.05 GB | 1,496 ms | **8.8×** |
| Go | **mutate.net** | 3 | 232 | 223 | 9 | 9 | 0 | 96.1% | 0 | 4.1 s | 4.0 s to 4.1 s | 10 s | 0.57 GB | 71 ms |  |
| Go | Gremlins 0.9.2 | 3 | 227 | 218 | 9 | 9 | 0 | 96.0% | 0 | 25.5 s | 24.9 s to 25.6 s | 92 s | 5.68 GB | 449 ms | **6.2×** |
| Python | **mutate.net** | 3 | 806 | 766 | 13 | 30 | 10 | 95.0% | 0 | 20.4 s | 20.3 s to 20.8 s | 59 s | 0.43 GB | 102 ms |  |
| Python | mutmut 3.10.0 | 3 | 755 | 717 | 11 | 38 | 0 | 95.0% | 0 | 65.7 s | 64.7 s to 69.1 s | 213 s | 1.79 GB | 348 ms | **3.2×** |
| Java | **mutate.net** | 3 | 313 | 304 | 9 | 9 | 0 | 97.1% | 1 | 21.5 s | 21.2 s to 22.9 s | 58 s | 0.85 GB | 274 ms |  |
| Java | PIT 1.24.0 | 3 | 268 | 260 | 5 | 8 | 0 | 97.0% | 0 | 20.2 s | 19.6 s to 36.1 s | 67 s | 3.92 GB | 302 ms | **0.9×** |
| C | **mutate.net** | 3 | 457 | 421 | 10 | 31 | 5 | 92.1% | 2 | 3.4 s | 3.3 s to 3.6 s | 8 s | 0.50 GB | 30 ms |  |
| C | Mull 0.40.0 | 3 | 214 | 196 | 4 | 18 | n/a | 91.6% | 0 | 1.2 s | 1.1 s to 1.3 s | 3 s | 0.15 GB | 22 ms | **0.4×** |
| C++ | **mutate.net** | 3 | 385 | 359 | 9 | 26 | 0 | 93.2% | 2 | 33.0 s | 32.9 s to 34.3 s | 108 s | 1.75 GB | 343 ms |  |
| C++ | Mull 0.40.0 | 3 | 165 | 146 | 8 | 19 | n/a | 88.5% | 0 | 15.2 s | 14.8 s to 15.5 s | 46 s | 0.96 GB | 368 ms | **0.5×** |
| PHP | **mutate.net** | 3 | 613 | 580 | 17 | 33 | 0 | 94.6% | 0 | 10.4 s | 10.3 s to 10.9 s | 21 s | 0.13 GB | 68 ms |  |
| PHP | Infection 0.35.16 | 3 | 509 | 484 | 6 | 25 | n/a | 95.1% | 0 | 17.7 s | 17.3 s to 18.5 s | 65 s | 0.15 GB | 139 ms | **1.7×** |

- **Small projects take longer than with preview8:** 1 to 10 s in most languages, such as 20 s instead of 10 s in Python and 4 s instead of 1 s in Go, and Java is now level with PIT. The Calculator has 9 to 52
  mutants that never end. The score counts them as killed since preview9, so each is run a second time, with higher limits, before it counts. That happens at
  the end of a run, on half of the cores. On larger projects it does not show.
- **TypeScript went the other way,** from 0.7× to 1.1× StrykerJS's speed, because [Vitest runs got faster](performance.md#speed-and-memory-in-preview-9).
- **Mull is faster on the C and C++ Calculator,** with fewer than half as many mutants. It mutates LLVM's intermediate code and builds once. More than half of mutate.net's time in C++ goes to
  compiling, twice: once with the mutants, and once for [code coverage](#code-coverage-in-the-reports), which Mull does not measure.
- **cargo-mutants gives each endless loop at least 20 s,** where mutate.net's hit limit stops most of them at once. One of its mutants fills the memory without end, and the system
  stopped that test process at 8 GB in every run.
- The C# Calculator was tested by Stryker.NET at its default mutation level, which makes fewer mutants.

### Bank, with unit and integration tests

Some of the integration tests add 2 or 12 ms to every store call, as a database would, so a Bank run is partly waiting: its CPU
time is far below its wall time. In C# one run mutates all seven projects of the solution (domain, application, infrastructure, contracts, the API and two web apps) with six test projects, and in F#
all three projects with three test projects. Left out are the same domain tests on other test frameworks, and the architecture, IL and browser tests. Every tool does
all of it in one run. The rows with unit tests alone mutate the domain and the application, the two projects that have them.

| Project | Tool | Runs | Mutants | Killed | of them by a limit | Survived | No coverage | Score | Errors | Wall time | Range | CPU time | Peak memory | Core time per mutant | mutate.net's speed |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| C# `Bank.Application` | **mutate.net** | 3 | 3,477 | 2,823 | 2 | 597 | 57 | 81.2% | 0 | 94.9 s | 92.4 s to 95.0 s | 260 s | 2.17 GB | 111 ms |  |
| C# `Bank.Application` | Stryker.NET 5.2.0 | 3 | 2,550 | 1,932 | 0 | 567 | 51 | 75.8% | 42 | 17 min 1 s | 16 min 59 s to 17 min 2 s | 331 s | 2.42 GB | 1,634 ms | **10.8×** |
| C# `Bank.Application` | Mutato 0.9.15 | 3 | 2,042 | 1,710 | 0 | 298 | 34 | 83.7% | 0 | 94.3 s | 93.2 s to 2 min 1 s | 106 s | 2.01 GB | 188 ms | **1.0×** |
| C# `Bank.Domain` | **mutate.net** | 3 | 685 | 514 | 2 | 141 | 30 | 75.0% | 0 | 56.7 s | 56.3 s to 59.2 s | 197 s | 2.06 GB | 346 ms |  |
| C# `Bank.Domain` | Mutato 0.9.15 | 3 | 441 | 297 | 0 | 112 | 32 | 67.3% | 0 | 50.7 s | 50.6 s to 51.7 s | 128 s | 1.39 GB | 496 ms | **0.9×** |
| C# `Bank.Infrastructure` | **mutate.net** | 3 | 70 | 43 | 0 | 22 | 5 | 61.4% | 0 | 25.5 s | 24.0 s to 26.2 s | 76 s | 1.09 GB | 1,570 ms |  |
| F# `Bank.Application` | **mutate.net** | 3 | 2,939 | 2,410 | 0 | 479 | 50 | 82.0% | 0 | 74.7 s | 73.0 s to 75.7 s | 228 s | 1.90 GB | 103 ms |  |
| F# `Bank.Application` | Mutato 0.9.15 | 3 | 1,869 | 1,482 | 0 | 361 | 26 | 79.3% | 0 | 71.3 s | 67.9 s to 85.0 s | 91 s | 1.80 GB | 155 ms | **1.0×** |
| F# `Bank.Domain` | **mutate.net** | 3 | 750 | 542 | 0 | 141 | 67 | 72.3% | 0 | 56.2 s | 55.8 s to 56.8 s | 190 s | 1.71 GB | 329 ms |  |
| F# `Bank.Infrastructure` | **mutate.net** | 3 | 46 | 27 | 0 | 16 | 3 | 58.7% | 0 | 18.8 s | 17.9 s to 18.9 s | 52 s | 0.99 GB | 1,748 ms |  |
| TypeScript React module | **mutate.net** | 3 | 448 | 386 | 0 | 57 | 5 | 86.2% | 0 | 2 min 13 s | 2 min 9 s to 2 min 15 s | 378 s | 1.01 GB | 1,201 ms |  |
| TypeScript React module | StrykerJS 10.2.0 | 3 | 368 | 326 | 0 | 38 | 4 | 88.6% | 2 | 2 min 35 s | 2 min 34 s to 2 min 49 s | 420 s | 0.93 GB | 1,699 ms | **1.2×** |
| TypeScript Angular module | **mutate.net** | 3 | 270 | 265 | 2 | 3 | 2 | 98.1% | 0 | 39.7 s | 39.5 s to 40.5 s | 135 s | 3.85 GB | 593 ms |  |
| Rust | **mutate.net** | 3 | 2,204 | 1,758 | 0 | 358 | 88 | 79.8% | 163 | 68.3 s | 67.8 s to 75.2 s | 47 s | 0.38 GB | 129 ms |  |
| Rust | cargo-mutants 27.1.0 | 3 | 2,017 | 1,627 | 0 | 390 | 0 | 80.7% | 207 | 16 min 46 s | 15 min 40 s to 17 min 39 s | 3,056 s | 0.84 GB | 1,994 ms | **14.7×** |
| Go | **mutate.net** | 3 | 1,692 | 1,356 | 14 | 298 | 38 | 80.1% | 1 | 59.6 s | 59.1 s to 64.9 s | 49 s | 0.45 GB | 144 ms |  |
| Go | Gremlins 0.9.2 | 3 | 1,648 | 1,110 | 9 | 351 | 187 | 67.4% | 5 | 2 min 29 s | 2 min 27 s to 2 min 33 s | 503 s | 1.47 GB | 408 ms | **2.5×** |
| Python | **mutate.net** | 3 | 9,176 | 7,786 | 0 | 1,197 | 193 | 84.9% | 0 | 4 min 19 s | 4 min 9 s to 4 min 26 s | 543 s | 0.70 GB | 115 ms |  |
| Python | mutmut 3.10.0 | 3 | 8,247 | 7,049 | 0 | 1,114 | 84 | 85.5% | 0 | 5 min 35 s | 5 min 22 s to 5 min 46 s | 593 s | 0.26 GB | 164 ms | **1.3×** |
| Java | **mutate.net** | 3 | 2,350 | 1,949 | 12 | 289 | 112 | 82.9% | 3 | 80.4 s | 79.7 s to 80.6 s | 84 s | 1.80 GB | 144 ms |  |
| Java | PIT 1.24.0 | 3 | 1,975 | 1,671 | 0 | 216 | 88 | 84.6% | 0 | 2 min 37 s | 2 min 32 s to 2 min 54 s | 460 s | 1.13 GB | 333 ms | **2.0×** |
| C | **mutate.net** | 3 | 3,474 | 2,719 | 16 | 562 | 193 | 78.3% | 0 | 56.5 s | 56.4 s to 56.6 s | 47 s | 0.36 GB | 69 ms |  |
| C | Mull 0.40.0 | 3 | 1,739 | 1,393 | 8 | 346 | n/a | 80.1% | 0 | 13 min 33 s | 13 min 32 s to 13 min 34 s | 135 s | 0.17 GB | 1,870 ms | **14.4×** |
| C++ | **mutate.net** | 3 | 2,511 | 2,013 | 20 | 375 | 123 | 80.2% | 28 | 5 min 48 s | 5 min 6 s to 5 min 51 s | 973 s | 1.94 GB | 583 ms |  |
| C++ | Mull 0.40.0 | 3 | 689 | 571 | 16 | 118 | n/a | 82.9% | 0 | 7 min 57 s | 7 min 55 s to 8 min 30 s | 540 s | 1.04 GB | 2,767 ms | **1.4×** |
| PHP | **mutate.net** | 3 | 4,760 | 3,721 | 11 | 851 | 188 | 78.2% | 0 | 95.8 s | 95.2 s to 96.4 s | 114 s | 0.20 GB | 84 ms |  |
| PHP | Infection 0.35.16 | 3 | 3,836 | 3,109 | 2 | 727 | n/a | 81.0% | 0 | 4 min 2 s | 3 min 46 s to 4 min 2 s | 364 s | 0.30 GB | 252 ms | **2.5×** |

- **Gremlins needs a memory limit on the Bank.** With its defaults the machine ran out of memory (15 GB) after 90 s on 2026-12-23, because some
  mutants fill the memory without end. These runs have `--test-memory-limit 1G`, which caps the memory of each mutant's tests.
- **Gremlins builds every mutant,** and Go keeps those builds. Its times are with that build cache filled: the very first run took 5 min 10 s on the Bank and 38.9 s on the Calculator. mutate.net's first runs took 64.9 s and 4.1 s.
- **Mull ran with `--no-cache`,** because it answers from the run before otherwise. mutate.net and the other tools ran without earlier results too.
- **Gremlins finds fewer of the Bank's mutants covered:** it reports 187 as not covered, mutate.net 38. 15 of the 187 are in
  the package with the test data, which mutate.net was told to leave out. Of the mutants its tests reached it killed 76.0%, mutate.net 82.0%.
- **On the Bank in Python mutate.net is ahead because it runs more processes at once.** mutmut runs one per core, 4 here; mutate.net may start up to 8, because the
  tests wait. Held to 4, it took 460 s on 2026-12-23, against 256 s on its own and 347 s with mutmut. It uses more memory, for 11% more mutants.
- **cargo-mutants has no coverage pass,** so mutants that no test reaches count as survived there. It ran with `-j 4`; its default is one job.
- **On the Bank in C mutate.net is 14.4× as fast.** Mull runs a whole test program for each mutant, and there the integration tests wait
  for a simulated database. mutate.net runs only the tests that reach the mutant.
- **The Bank in C++ takes mutate.net 5 min 48 s against 7 min 57 s with Mull.** More than half of mutate.net's time is compiling, twice, because 28 mutants did not
  compile the first time.
- **Mull and Infection leave out mutants on lines that no test reaches,** so their scores are about tested code only and "No coverage" is n/a. Counted that way, mutate.net has 82.9% on the Bank in C, 84.3% in
  C++ and 81.4% in PHP, next to Mull's 80.1% and 82.9% and Infection's 81.0%, with other mutants.
- PIT, Mull and Infection make fewer mutants, each with its default mutators. mutate.net has every kind of mutant that Infection makes by default
  ([php.md](php.md#mutators)). The PHP errors that Infection reports are counted as kills here.
- **Nearly every verdict was the same in all runs of mutate.net.** C#, F#, Go, Java, PHP and C++ had no difference on the Bank. In Python 2 of 9,176 mutants changed and in C 1 of 3,474, all in the ranking of the
  customers with the largest contracts: for equal amounts the sample sorts by customer id, and its tests use random ids, so it is chance whether a test sees the changed order. These
  samples ran five times instead of three.

**Processes are added when tests wait.** Outside .NET, mutate.net starts with half as many processes as there are cores, 2 here. It then
looks at the cores every second and adds processes when they sit idle, up to twice the cores, or one per core for
JavaScript/TypeScript. What that gained was measured on 2026-12-23, on another container:

| Project | Always 2 processes | Added when cores sit idle |
| --- | ---: | ---: |
| Bank, Rust | 261 s | 69 s |
| Bank, Go | 209 s | 57 s |
| Bank, Python | 928 s | 256 s |
| Bank, React module | 387 s | 215 s |
| Bank, Angular module | 38 s | 38 s |
| Calculator, TypeScript | 87 s | 62 s |
| Calculator, Rust | 6.2 s | 6.1 s |
| Calculator, Go | 0.7 s | 0.8 s |
| Calculator, Python | 10.4 s | 10.0 s |

### Next to Mutato

[Mutato](https://mutato.dev/) 0.9.15 (MIT, a preview) is a new C# and F# tool with the same approach: every mutant in one build, coverage per
test, warm test processes. The first runs are those of the tables above; the repeat runs followed on the same container: medians of 3 runs, one run at a time, each tool with its defaults.

Both tools compile the test assemblies to machine code and keep them for the next run. In a **first run** those files were deleted before every run; in a
**repeat run** they were there. The compiler itself, a 26 MB download, was there in both.

| Project and tests | Tool | Mutants | Killed | of them by a limit | Survived | No coverage | Score | First run | Range | Repeat run | CPU time, first run | Peak memory, first run | mutate.net's speed, first run | Repeat run |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator, C#, unit | **mutate.net** | 604 | 530 | 50 | 22 | 52 | 87.7% | 17.4 s | 17.0 s to 21.2 s | 15.4 s | 52 s | 0.97 GB | **1.04×** | **0.99×** |
| Calculator, C#, unit | Mutato 0.9.15 | 348 | 299 | 4 | 13 | 36 | 85.9% | 18.0 s | 15.6 s to 19.6 s | 15.2 s | 32 s | 1.19 GB |  |  |
| Calculator, C#, unit and integration | **mutate.net** | 604 | 593 | 44 | 11 | 0 | 98.2% | 20.4 s | 20.2 s to 21.7 s | 20.2 s | 61 s | 1.37 GB | **1.02×** | **0.91×** |
| Calculator, C#, unit and integration | Mutato 0.9.15 | 348 | 337 | 4 | 11 | 0 | 96.8% | 20.9 s | 20.0 s to 22.6 s | 18.5 s | 44 s | 1.21 GB |  |  |
| Calculator, F#, unit and integration | **mutate.net** | 508 | 490 | 26 | 18 | 0 | 96.5% | 23.9 s | 23.4 s to 28.0 s | 20.8 s | 77 s | 1.04 GB | **1.13×** | **1.19×** |
| Calculator, F#, unit and integration | Mutato 0.9.15 | 302 | 286 | 9 | 16 | 0 | 94.7% | 26.9 s | 26.7 s to 27.6 s | 24.9 s | 53 s | 0.93 GB |  |  |
| `Bank.Application`, C#, unit | **mutate.net** | 3,477 | 1,179 | 2 | 329 | 1,969 | 33.9% | 22.0 s | 21.8 s to 22.2 s | 17.3 s | 65 s | 0.93 GB | **0.72×** | **0.78×** |
| `Bank.Application`, C#, unit | Mutato 0.9.15 | 2,042 | 788 | 0 | 246 | 1,008 | 38.6% | 15.9 s | 15.5 s to 16.2 s | 13.4 s | 40 s | 0.92 GB |  |  |
| `Bank.Application`, C#, unit and integration | **mutate.net** | 3,477 | 2,823 | 2 | 597 | 57 | 81.2% | 94.9 s | 92.4 s to 95.0 s | 91.3 s | 260 s | 2.17 GB | **0.99×** | **1.30×** |
| `Bank.Application`, C#, unit and integration | Mutato 0.9.15 | 2,042 | 1,710 | 0 | 298 | 34 | 83.7% | 94.3 s | 93.2 s to 2 min 1 s | 1 min 59 s | 106 s | 2.01 GB |  |  |
| `Bank.Application`, F#, unit and integration | **mutate.net** | 2,939 | 2,410 | 0 | 479 | 50 | 82.0% | 74.7 s | 73.0 s to 75.7 s | 74.0 s | 228 s | 1.90 GB | **0.95×** | **0.92×** |
| `Bank.Application`, F#, unit and integration | Mutato 0.9.15 | 1,869 | 1,482 | 0 | 361 | 26 | 79.3% | 71.3 s | 67.9 s to 85.0 s | 68.3 s | 91 s | 1.80 GB |  |  |
| `Bank.Domain`, C#, unit and integration | **mutate.net** | 685 | 514 | 2 | 141 | 30 | 75.0% | 56.7 s | 56.3 s to 59.2 s | 52.6 s | 197 s | 2.06 GB | **0.89×** | **0.97×** |
| `Bank.Domain`, C#, unit and integration | Mutato 0.9.15 | 441 | 297 | 0 | 112 | 32 | 67.3% | 50.7 s | 50.6 s to 51.7 s | 51.1 s | 128 s | 1.39 GB |  |  |

- **The two take about the same time:** 0.89 to 1.13× on six of the seven first runs. Mutato is clearly faster on `Bank.Application` with unit tests alone (0.72×).
- **mutate.net tests 55 to 74% more mutants in that time,** so it needs less for each: 135 ms of a core against 241 ms on the C# Calculator, and 111 ms against 188 ms on `Bank.Application`.
- **preview8 was faster than Mutato 0.9.10 on five of six.** Both changed. Mutato got faster, most of all in F#. mutate.net [looks a second time](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) at each mutant
  that a limit stopped, which takes 3 to 4 s on the Calculator.
- **mutate.net uses more processor time,** 1.4 to 2.5 times as much, and 0.8 to 1.5 times the memory. It starts up to 12 test processes on 4 cores while the tests wait, where Mutato has 3.
- **Mutato's times with all tests of `Bank.Application` vary:** 93 to 121 s, with nearly the same verdicts.
- **How it was counted:** Mutato counts a mutant that hangs as killed, like mutate.net since preview9. mutate.net ran with
  `--no-cache --no-result-cache`; Mutato without its history, and its build output was deleted before every run. Stryker.NET 5.2.0 does not mutate F#: it stops with "Language not supported: Fsharp".

**With the same number of processes.** Each tool chooses for itself how many test processes it starts. Here all three were told to use 4 (`--concurrency 4`, in Mutato `--workers 4`):

| Project | Tool | Its own choice | 4 processes | CPU time | Peak memory | Core time per mutant |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Calculator, C#, unit and integration | **mutate.net** | 20.4 s | 19.1 s | 58 s | 1.34 GB | 127 ms |
| Calculator, C#, unit and integration | Mutato 0.9.15 | 20.9 s | 18.4 s | 38 s | 1.37 GB | 212 ms |
| Calculator, C#, unit and integration | Stryker.NET 5.2.0 | 4 min 16 s | 2 min 24 s | 515 s | 3.58 GB | 1,547 ms |
| `Bank.Application`, C#, unit and integration | **mutate.net** | 94.9 s | 3 min 15 s | 190 s | 1.38 GB | 228 ms |
| `Bank.Application`, C#, unit and integration | Mutato 0.9.15 | 94.3 s | 97.9 s | 91 s | 1.99 GB | 195 ms |
| `Bank.Application`, C#, unit and integration | Stryker.NET 5.2.0 | 17 min 1 s | 9 min 28 s | 328 s | 3.70 GB | 910 ms |

- **On the C# Calculator nothing changes between mutate.net and Mutato:** 19.1 s and 18.4 s, close to their own choice.
- **On `Bank.Application` mutate.net needs more processes than cores.** Its tests wait for a simulated database, so with 4 processes it takes 3 min 15 s, twice as long as Mutato
  (97.9 s), and each mutant takes more of a core (228 ms against 195 ms). Left alone, mutate.net sees that cores are idle, adds processes, and takes 94.9 s. Mutato takes about the same time
  either way. If you set `--concurrency` yourself, set it above the number of cores for tests that wait.
- **Stryker.NET gets faster with 4 processes than with its own choice of 2** (half of the cores): 2 min 24 s instead of 4 min 16 s and 9 min 28 s instead of 17 min 1 s. Next to mutate.net with 4
  that is 7.5× on the Calculator and 2.9× on `Bank.Application`; next to mutate.net with its own choice 7.0× and 6.0×.

The repeat runs are in [2026-12-31-mutato-repeat.jsonl](../bench/results/2026-12-31-mutato-repeat.jsonl) and those with 4 processes in
[2026-12-31-same-processes.jsonl](../bench/results/2026-12-31-same-processes.jsonl). Reproduce with `MUTATE_BENCH_WARM=1` and `MUTATE_BENCH_CONCURRENCY=4`. The runs with Mutato 0.9.10 are in
[2026-12-27-samples.jsonl](../bench/results/2026-12-27-samples.jsonl) and [2026-12-27-mutato-repeat.jsonl](../bench/results/2026-12-27-mutato-repeat.jsonl).

### What the integration tests kill

The same code mutated with the unit tests alone, then with the integration tests too. "Survivors killed" are the mutants that
survived the unit tests and that an integration test killed. "Uncovered mutants killed" are mutants in code that no unit test
runs. The rows with FsCheck start from unit and integration tests and add the property tests.

| Sample | Killed, before | Survived | No coverage | Score | Killed, after | Survived | No coverage | Score | Survivors killed | Uncovered mutants killed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator, C# | 530 | 22 | 52 | 87.7% | 593 | 11 | 0 | 98.2% | 12 of 22 | 51 of 52 |
| Calculator, F# | 434 | 26 | 48 | 85.4% | 490 | 18 | 0 | 96.5% | 8 of 26 | 48 of 48 |
| Calculator, F#, integration then FsCheck | 490 | 18 | 0 | 96.5% | 494 | 14 | 0 | 97.2% | 4 of 18 | 0 of 0 |
| Calculator, TypeScript | 601 | 38 | 82 | 83.4% | 692 | 29 | 0 | 96.0% | 11 of 38 | 80 of 82 |
| Calculator, Rust | 344 | 10 | 42 | 86.9% | 384 | 11 | 1 | 97.0% | 0 of 10 | 40 of 42 |
| Calculator, Go | 204 | 9 | 19 | 87.9% | 223 | 9 | 0 | 96.1% | 1 of 9 | 18 of 19 |
| Calculator, Python | 672 | 51 | 83 | 83.4% | 766 | 30 | 10 | 95.0% | 23 of 51 | 71 of 83 |
| Calculator, Java | 272 | 11 | 30 | 86.9% | 304 | 9 | 0 | 97.1% | 3 of 11 | 29 of 30 |
| Calculator, C | 367 | 26 | 64 | 80.3% | 421 | 31 | 5 | 92.1% | 1 of 26 | 53 of 64 |
| Calculator, C++ | 324 | 26 | 35 | 84.2% | 359 | 26 | 0 | 93.2% | 1 of 26 | 34 of 35 |
| Calculator, PHP | 523 | 37 | 53 | 85.3% | 580 | 33 | 0 | 94.6% | 6 of 37 | 51 of 53 |
| Bank, C# `Bank.Application` | 1,179 | 329 | 1,969 | 33.9% | 2,823 | 597 | 57 | 81.2% | 146 of 329 | 1,498 of 1,969 |
| Bank, C# `Bank.Domain` | 480 | 127 | 78 | 70.1% | 514 | 141 | 30 | 75.0% | 10 of 127 | 24 of 78 |
| Bank, F# `Bank.Application` | 1,264 | 389 | 1,286 | 43.0% | 2,410 | 479 | 50 | 82.0% | 160 of 389 | 986 of 1,286 |
| Bank, F# `Bank.Application`, integration then FsCheck | 2,410 | 479 | 50 | 82.0% | 2,480 | 421 | 38 | 84.4% | 60 of 479 | 10 of 50 |
| Bank, F# `Bank.Domain` | 478 | 139 | 133 | 63.7% | 542 | 141 | 67 | 72.3% | 22 of 139 | 42 of 133 |
| Bank, F# `Bank.Domain`, integration then FsCheck | 542 | 141 | 67 | 72.3% | 600 | 145 | 5 | 80.0% | 20 of 141 | 38 of 67 |
| Bank, TypeScript React module | 179 | 13 | 256 | 40.0% | 386 | 57 | 5 | 86.2% | 1 of 13 | 206 of 256 |
| Bank, TypeScript Angular module | 205 | 0 | 65 | 75.9% | 265 | 3 | 2 | 98.1% | 0 of 0 | 60 of 65 |
| Bank, Rust | 1,099 | 291 | 814 | 49.9% | 1,758 | 358 | 88 | 79.8% | 64 of 291 | 595 of 814 |
| Bank, Go | 758 | 195 | 739 | 44.8% | 1,356 | 298 | 38 | 80.1% | 43 of 195 | 555 of 739 |
| Bank, Python | 3,082 | 919 | 5,175 | 33.6% | 7,786 | 1,197 | 193 | 84.9% | 350 of 919 | 4,354 of 5,175 |
| Bank, Java | 1,016 | 208 | 1,126 | 43.2% | 1,949 | 289 | 112 | 82.9% | 54 of 208 | 879 of 1,126 |
| Bank, C | 1,487 | 327 | 1,660 | 42.8% | 2,719 | 562 | 193 | 78.3% | 93 of 327 | 1,139 of 1,660 |
| Bank, C++ | 1,182 | 265 | 1,064 | 47.1% | 2,012 | 376 | 123 | 80.1% | 68 of 265 | 762 of 1,064 |
| Bank, PHP | 2,133 | 588 | 2,039 | 44.8% | 3,721 | 851 | 188 | 78.2% | 128 of 588 | 1,460 of 2,039 |

- **Survived can go up while the score goes up too:** code that no test ran before is now run, and some of its mutants survive.

### How alike the mutant counts are

The ports have the same modules, rules and tests, so the difference is what each language's syntax and mutators offer.

| Language | Calculator | Next to C# | Bank | Next to C# |
| --- | ---: | ---: | ---: | ---: |
| C# | 604 | 100% | 4,232 | 100% |
| F# | 508 | 84% | 3,735 | 88% |
| TypeScript | 721 | 119% |  |  |
| Rust | 396 | 66% | 2,204 | 52% |
| Go | 232 | 38% | 1,692 | 40% |
| Python | 806 | 133% | 9,176 | 217% |
| Java | 313 | 52% | 2,350 | 56% |
| C | 457 | 76% | 3,474 | 82% |
| C++ | 385 | 64% | 2,511 | 59% |
| PHP | 613 | 101% | 4,760 | 112% |

- **The changes that every language has come out alike.** Mutants of the Bank by kind, with the same rules in each port:

  | Kind | C# | F# | Rust | Go | Python | Java | C | C++ | PHP |
  | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
  | Comparisons (`rel`, `eq`, and `identity` in PHP) | 735 | 687 | 874 | 926 | 739 | 771 | 1,257 | 923 | 864 |
  | Arithmetic (`arith`) | 208 | 302 | 366 | 212 | 194 | 85 | 396 | 237 | 237 |
  | Logic (`logic`) | 147 | 105 | 114 | 137 | 108 | 131 | 157 | 138 | 338 |

  77 of Go's comparisons are `nil` checks on errors. C has the most comparisons because it checks status codes and null pointers by hand.
  Java's Bank calculates with `BigDecimal` methods, so it has little arithmetic to change.
- **Python has twice as many** because it has mutators the others do not: every argument of a call is replaced by `None` or
  removed (4,496 mutants), and so is every assigned value. mutmut makes the same kinds.
- **Rust and Go have fewer** because they have no mutators for strings and for removing single statements or conditions. Rust
  replaces whole function bodies instead (335).
- **F# is close to C#:** nearly the same mutators. Its Bank has no `ConfigureAwait` calls to change (202 mutants in C#), and fewer
  statements and blocks to remove because the code is made of expressions.

### One project, every kind of .NET test

| Project and tests | Runs | Mutants | Killed | of them by a limit | Survived | No coverage | Score | Wall time | CPU time | Peak memory |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Bank.Domain`, xUnit v3 on Microsoft.Testing.Platform | 3 | 685 | 480 | 2 | 127 | 78 | 70.1% | 23.2 s | 71 s | 0.76 GB |
| `Bank.Domain`, TUnit on Microsoft.Testing.Platform | 3 | 685 | 480 | 2 | 127 | 78 | 70.1% | 20.4 s | 60 s | 0.83 GB |
| `Bank.Domain`, xUnit v2 on VSTest | 3 | 685 | 480 | 2 | 127 | 78 | 70.1% | 17.2 s | 49 s | 0.73 GB |
| `Bank.Domain`, NUnit on VSTest | 3 | 685 | 480 | 2 | 127 | 78 | 70.1% | 17.9 s | 53 s | 0.84 GB |
| `Bank.Domain`, xUnit v3 on VSTest | 3 | 685 | 480 | 2 | 127 | 78 | 70.1% | 71.3 s | 258 s | 1.29 GB |
| `Bank.Operations` (Blazor), bUnit | 3 | 196 | 172 | 0 | 23 | 1 | 87.8% | 21.0 s | 67 s | 1.21 GB |
| `Bank.Contracts`, IL tests with `--il generated` | 3 | 1,323 | 696 | 4 | 399 | 228 | 52.6% | 86.1 s | 311 s | 0.79 GB |
| `Bank.Application`, architecture tests | 3 | 250 | 53 | 0 | 197 | 0 | 21.2% | 89.4 s | 318 s | 1.25 GB |

- **All five test frameworks give every mutant of `Bank.Domain` the same verdict,** with the same 88 tests.
- **xUnit v3 on VSTest takes three to four times as long,** because its adapter starts a new process for every run. On
  Microsoft.Testing.Platform the same tests are as fast as the others.
- The architecture row counts only the `arch.*` mutants, the ones those tests can judge.

Reproduce with `MUTATE_BENCH_BANK_RUNS=3 python3 bench/run_sample_benchmarks.py --results results.jsonl --runs 3`, then
`python3 bench/sample_tables.py results.jsonl` writes the tables of this section (`--reports` those about the integration tests and the kinds of mutants). Every run is in
[2026-12-31-samples.jsonl](../bench/results/2026-12-31-samples.jsonl). The runs of preview8 are in
[2026-12-27-samples.jsonl](../bench/results/2026-12-27-samples.jsonl), those of preview7 in
[2026-12-24-samples.jsonl](../bench/results/2026-12-24-samples.jsonl) and
[2026-12-24-java-c-cpp-php.jsonl](../bench/results/2026-12-24-java-c-cpp-php.jsonl), and older ones next to them.

## 1.0.0-preview7, every feature together

Measured on 2026-12-22 with a Release package of the preview7 code with every feature merged (commit 46b58b8),
next to preview6 from NuGet, Stryker.NET 5.2.0 and StrykerJS 10.2.0. Everything ran on one cloud container
(4 vCPUs, Ubuntu 24.04, .NET SDK 11.0.101, Node.js 22.24.0), one run at a time, from clean build output and without cached
results, through `bench/measure_run.py`. Times are medians of the runs in the Runs column. The small projects had a warm-up
run first; Mutate.Core, Bank and the command runner did not.
"Mutants tested" is Killed + Survived. Timeouts and compile errors do not count as mutants, so they have columns of their
own. These builds still reported a hit limit as a timeout, so Timeouts holds both.
**This is not the test machine above,** so compare these rows only with each other. The sections further down that belong to
one preview7 feature were measured while it was built, on other containers; where they differ, these numbers are the newer ones.

### C# and F#

| Project | Tool | Runs | Mutants tested | Killed | Survived | Timeouts | Compile errors | Wall time | CPU time | Peak memory | vs Stryker.NET |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Bank.Application, 368 tests | **mutate.net 1.0.0-preview7** | 3 | 3,219 | 2,427 | 792 | 16 | 0 | **183.4 s** | 288.8 s | 3.84 GB | **5.3×** |
| Bank.Application, 368 tests | mutate.net 1.0.0-preview6 | 3 | 3,219 | 2,427 | 792 | 16 | 0 | 174.1 s | 285.2 s | 4.17 GB | 5.6× |
| Bank.Application, 368 tests | Stryker.NET 5.2.0, MTP runner, `--mutation-level Complete` | 1 | 2,411 | 1,526 | 885 | 0 | 42 | 974.4 s | 266.2 s | 1.31 GB |  |
| Mutate.Core | **mutate.net 1.0.0-preview7** | 3 | 3,369 | 2,278 | 1,091 | 50 | 18 | **73.1 s** | 210.7 s | 2.96 GB | **3.9×** |
| Mutate.Core | mutate.net 1.0.0-preview6 | 2 | 3,369 | 2,278 | 1,091 | 50 | 18 | 84.0 s | 227.3 s | 3.38 GB | 3.4× |
| Mutate.Core | Stryker.NET 5.2.0, MTP runner | 1 | 2,442 | 1,482 | 960 | 20 | 440 | 281.7 s | 483.3 s | 6.38 GB |  |
| Calculator, 7 tests | **mutate.net 1.0.0-preview7** | 5 | 28 | 22 | 6 | 2 | 2 | **5.4 s** | 8.5 s | 613 MB | **2.0×** |
| Calculator, 7 tests | mutate.net 1.0.0-preview6 | 5 | 28 | 22 | 6 | 2 | 2 | 5.6 s | 8.8 s | 615 MB | 2.0× |
| Calculator, 7 tests | Stryker.NET 5.2.0, MTP runner | 5 | 18 | 13 | 5 | 0 | 1 | 10.9 s | 12.9 s | 378 MB |  |
| PropertyBased, 10 CsCheck tests | **mutate.net 1.0.0-preview7** | 5 | 107 | 90 | 17 | 1 | 0 | **15.5 s** | 44.9 s | 1.03 GB | **0.9×** |
| PropertyBased, 10 CsCheck tests | Stryker.NET 5.2.0, MTP runner | 5 | 39 | 33 | 6 | 0 | 1 | 14.0 s | 22.6 s | 440 MB |  |
| PropertyBased, 6 FsCheck properties | **mutate.net 1.0.0-preview7** | 5 | 45 | 39 | 6 | 0 | 0 | **5.6 s** | 9.5 s | 722 MB | **1.8×** |
| PropertyBased, 6 FsCheck properties | Stryker.NET 5.2.0, MTP runner | 5 | 19 | 17 | 2 | 0 | 1 | 10.0 s | 12.4 s | 406 MB |  |
| fsharp-calculator (F#) | **mutate.net 1.0.0-preview7** | 5 | 77 | 54 | 23 | 0 | 0 | **7.4 s** | 8.1 s | 688 MB |  |
| fsharp-calculator (F#) | mutate.net 1.0.0-preview6 | 5 | 57 | 39 | 18 | 0 | 1 | 7.6 s | 11.0 s | 848 MB |  |

### JavaScript/TypeScript

The same TypeScript calculator with 7 tests for every runner.

| Test runner | Tool | Runs | Mutants tested | Killed | Survived | Timeouts | Compile errors | Wall time | CPU time | Peak memory | vs StrykerJS |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Vitest 5 | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **3.09 s** | 6.2 s | 513 MB | **1.0×** |
| Vitest 5 | mutate.net 1.0.0-preview6 | 5 | 34 | 28 | 6 | 2 | 0 | 2.89 s | 5.8 s | 512 MB | 1.1× |
| Vitest 5 | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 3.12 s | 7.8 s | 759 MB |  |
| Jest 30 | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **2.87 s** | 6.4 s | 649 MB | **2.3×** |
| Jest 30 | mutate.net 1.0.0-preview6 | 5 | 34 | 28 | 6 | 2 | 0 | 3.07 s | 7.1 s | 649 MB | 2.1× |
| Jest 30 | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 6.57 s | 19.0 s | 2.02 GB |  |
| Mocha 12 | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **1.48 s** | 3.1 s | 376 MB | **1.5×** |
| Mocha 12 | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 2.23 s | 5.2 s | 528 MB |  |
| Jasmine 7 | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **1.01 s** | 1.6 s | 351 MB | **1.9×** |
| Jasmine 7 | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 1.89 s | 4.2 s | 479 MB |  |
| Karma, Chromium | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **3.21 s** | 5.4 s | 2.34 GB | **3.6×** |
| Karma, Chromium | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 11.4 s | 11.0 s | 4.81 GB |  |
| Cucumber 12 | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **1.49 s** | 2.4 s | 407 MB | **1.5×** |
| Cucumber 12 | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 2.27 s | 5.1 s | 551 MB |  |
| Tap (`node:test`) | **mutate.net 1.0.0-preview7** | 5 | 34 | 28 | 6 | 2 | 0 | **3.02 s** | 7.4 s | 350 MB | **1.0×** |
| Tap (`node:test`) | StrykerJS 10.2.0 | 5 | 36 | 28 | 8 | 1 | 0 | 2.99 s | 8.7 s | 716 MB |  |
| Command, `npm test` | **mutate.net 1.0.0-preview7** | 3 | 44 | 28 | 16 | 2 | 0 | **16.9 s** | 44.0 s | 796 MB | **0.8×** |
| Command, `npm test` | StrykerJS 10.2.0 | 3 | 44 | 28 | 16 | 1 | 0 | 13.2 s | 33.7 s | 958 MB |  |

- **Mutate.Core ran without one of its test files,** `TestLibraryMutatorsTests.cs`, for every tool. It has FsCheck and
  CsCheck code inside strings, and mutate.net found property tests by text then, so the project would have got `property.*` mutants
  and a 30 s time limit it does not need (143 s for the whole run, one run).
- **preview6 and preview7 tested the same mutants on Mutate.Core and Bank,** so those two rows compare speed only. On
  F#, preview7 tests more: 77 mutants against 57.
- **preview7 is as fast as preview6** within what runs vary by here: Bank took 182 to 215 s with preview7 and 172 to 191 s with
  preview6 (3 runs each), Mutate.Core 68 to 74 s and 80 to 88 s.
- **preview6 cannot run** VSTest projects, TUnit projects with a failing `[Explicit]` test or the six new JavaScript runners.
- **The command runner is slower than StrykerJS** because this build ran half the cores' worth of commands at once (2
  here) and StrykerJS one per core (4). `--concurrency 3` made them level. The released preview7 starts with 2 as well,
  but adds more when cores sit idle.
- **Tap is level:** both tools start a Node.js process per test file for every mutant.
- StrykerJS ran Cucumber 12, because it fails on Cucumber 13 here; mutate.net runs both.
- The raw runs are in `bench/results/2026-12-22-preview7-combined.jsonl`.

## Next to Stryker.NET and StrykerJS

Same projects, same tests, whole runs from start to report, median of 5 runs after one warm-up run. The tools'
mutator sets differ; mutate.net generates at least as many mutants as Stryker on each project.

| Project | Tool | Mutants | Wall time | CPU time (all processes) | Peak memory (all processes) | Processes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| C#, Calculator sample | mutate.net (`dotnet mutate`, MSBuild load) | 29 | 6,454 ms | 13.9 s | 693 MB | 15 |
| C#, Calculator sample | Stryker.NET 5.2.0 | 26 | 10.1 s | 21.8 s | 691 MB | 42 |
| C#, Mutate.Core with its tests | mutate.net (`dotnet mutate`) | 594 | 10.9 s | 41.5 s | 2.54 GB | 10 |
| C#, Mutate.Core with its tests | Stryker.NET 5.2.0 | 580 | 29.6 s | 73.9 s | 6.70 GB | 48 |
| TypeScript on Vitest | mutate.net (Babel engine) | 46 | 8,008 ms | 30.1 s | 1.74 GB | 55 |
| TypeScript on Vitest | mutate.net (Rust engine) | 46 | 8,029 ms | 29.4 s | 1.73 GB | 64 |
| TypeScript on Vitest | StrykerJS 10.2.0 | 45 | 8,859 ms | 25.2 s | 1.41 GB | 34 |
| TypeScript on Jest | mutate.net (Babel engine) | 46 | 9,536 ms | 44.9 s | 3.09 GB | 10 |
| TypeScript on Jest | mutate.net (Rust engine) | 46 | 9,611 ms | 44.7 s | 3.08 GB | 19 |
| TypeScript on Jest | StrykerJS 10.2.0 | 45 | 13.9 s | 87.8 s | 5.91 GB | 52 |

- On Mutate.Core, mutate.net reused its cached compiler inputs but not earlier results (`--no-result-cache`); the
  test project targets two frameworks, so it ran with `--property TargetFramework=net11.0`. Killed: mutate.net 280
  of 594, Stryker.NET 173 of 580 (38.6 %).
- The C# rows were measured again on 2026-12-21, after a fix: until then mutate.net asked `dotnet build` for the
  test project's `TargetPath` with `-getProperty`, which only evaluates the project, so the test project was not
  built (a clean checkout failed; otherwise the last build's assembly was used). It now builds with `-t:Build`.
- On the small samples most of the time is starting test hosts and running the baseline, so the gap is smaller.
- The Stryker runs are in `bench/results/2026-12-19-stryker.json`. StrykerJS ran in copies of the samples with
  `@stryker-mutator/core` and the matching runner plugin installed; the samples themselves were not changed.

## The other JavaScript test runners, next to StrykerJS

Mocha, Jasmine, Karma, Cucumber, Tap and the command runner are new in 1.0.0-preview7 (see
[javascript-test-runners.md](javascript-test-runners.md)). **These rows are from another machine** than the rest of
this page: a cloud container with 4 vCPUs, .NET SDK 11.0.101, on 2026-12-22. Do not compare them with the Vitest and
Jest rows above. Each project is the same TypeScript calculator with 7 tests (`tests/fixtures/<runner>-calculator`; the
command runner used the Mocha one). Whole runs through `bench/measure_run.py`, median of 5 after a warm-up run,
mutate.net with `--no-cache --no-result-cache`, StrykerJS with `coverageAnalysis: perTest`, both with their default
concurrency.

| Test runner | Tool | Mutants tested | Wall time | CPU time (all processes) | Peak memory (all processes) | Processes (sampled) |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Mocha 12 | mutate.net | 34 | 1,680 ms | 3.4 s | 374 MB | 12 |
| Mocha 12 | StrykerJS 10.2.0 | 36 | 2,635 ms | 6.0 s | 534 MB | 12 |
| Jasmine 7 | mutate.net | 34 | 1,068 ms | 1.6 s | 368 MB | 10 |
| Jasmine 7 | StrykerJS 10.2.0 | 36 | 2,436 ms | 5.6 s | 496 MB | 11 |
| Karma, Chromium | mutate.net | 34 | 3,293 ms | 5.7 s | 2.34 GB | 32 |
| Karma, Chromium | StrykerJS 10.2.0 | 36 | 11.6 s | 11.5 s | 4.82 GB | 68 |
| Cucumber 12 | mutate.net | 34 | 1,621 ms | 2.6 s | 395 MB | 10 |
| Cucumber 12 | StrykerJS 10.2.0 | 36 | 2,764 ms | 6.2 s | 548 MB | 14 |
| Tap (`node:test`) | mutate.net | 34 | 3,538 ms | 8.3 s | 347 MB | 58 |
| Tap (`node:test`) | StrykerJS 10.2.0 | 36 | 3,498 ms | 9.7 s | 716 MB | 50 |
| Command, `npm test` | mutate.net | 44 | 19.0 s | 49.8 s | 768 MB | 245 |
| Command, `npm test` | StrykerJS 10.2.0 | 44 | 15.3 s | 41.6 s | 960 MB | 233 |

- **Both tools killed 28 mutants on every runner.** mutate.net also stopped 2 endless loops and StrykerJS 1, which are not in the
  mutants tested. mutate.net makes 46 mutants and StrykerJS 45; mutants that no
  test reaches are not in the table's counts. The command runner has no coverage, so it tests all of them.
- **Command:** mutate.net ran 2 commands at once here and StrykerJS 4. With `--concurrency 3` mutate.net took 14.9 s
  (median of 3 runs).
- **Cucumber** is version 12, because StrykerJS 10.2.0 failed in its first test run with Cucumber 13.3.0.
- **Jasmine 7** is outside the range StrykerJS's Jasmine runner declares (below 7), but it ran.
- The raw runs are in `bench/results/2026-12-22-js-runners.jsonl`. Where the time goes per phase is in
  [performance.md](performance.md#javascript-test-runners).

## Rust, next to cargo-mutants

Same method: whole runs through `bench/Measure-Run.ps1`, start to report, median of 5 runs after one warm-up run,
each tool on its own scratch copy of the project in `%TEMP%` (cargo-mutants writes `mutants.out` into the tree).
mutate.net ran as `dotnet-mutate run --project <copy> --output <temp> --no-result-cache`. Measured 2026-12-19 with
rustc 1.100.1 and cargo-mutants 27.1.0.

| Project | Tool | Mutants | Wall time | CPU time (all processes) | Peak memory (all processes) | Processes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| rust-calculator sample | mutate.net (`dotnet mutate`) | 59 | 2,182 ms | 3,750 ms | 226 MB | 62 |
| rust-calculator sample | cargo-mutants 27.1.0, `-j 8` | 58 | 22.2 s | 101.7 s | 1.45 GB | 566 |
| rust-calculator sample | cargo-mutants 27.1.0, default (1 job) | 58 | 70.7 s | 87.5 s | 239 MB | 531 |
| strsim 0.11.1 | mutate.net (`dotnet mutate`) | 369 | 16.4 s | 99.2 s | 269 MB | 309 |
| strsim 0.11.1 | cargo-mutants 27.1.0, `-j 8` | 363 | 270.8 s | 2,201 s | 5.83 GB | 7,582 |

- mutate.net builds each test binary once with every mutant in it and runs it per mutant in 8 parallel hosts;
  cargo-mutants rebuilds the crate for each mutant. It defaults to one job, so its main rows use `-j 8` to match
  mutate.net's parallelism; the one-job row on the sample shows the default. A single default run on strsim was
  stopped after about 25 minutes with fewer than half of its mutants tested, so it has no row.
- strsim 0.11.1 is the crates.io release as it sits in the local cargo registry, with its own unit, integration
  and doc tests; it was copied unchanged. The rust-calculator sample is `tests/fixtures/rust-calculator`.
- Results: on the sample mutate.net killed 43 of 59 (4 survived, 12 not covered), cargo-mutants caught 43 of 58
  (15 missed). On strsim mutate.net killed 226 of 369 (44 survived, 92 not covered, 4 timeouts, 3 compile
  errors), cargo-mutants caught 276 of 363 (80 missed, 3 unviable, 4 timeouts).
- **The two tools do not run the same tests on strsim.** cargo-mutants runs the doc tests too, mutate.net does not. Without them
  cargo-mutants catches 224 instead of 276, and its run is about half as long (checked on Linux on 2026-12-26). So the strsim times
  above, on both systems, are not for the same work.
- Other benchmarks were running on the machine during the first two measured cargo-mutants runs on strsim
  (395 s and 495 s); the other three took 256 to 271 s, so the median is affected little.

## Python next to mutmut

This section is Windows, measured 2026-12-21 with the function-copy engine; mutmut is compared
under Linux in [Linux (WSL 2)](#linux-wsl-2). It runs on Windows too since 3.9.0, with a new Python process for every mutant, but
that was not measured. Whole runs through `bench/Measure-Run.ps1`, start to report, each tool on its own scratch copy. The CPU, core and
clock figures are machine-wide (see the script): CPU time is the busy time of every core during the run, less what
the machine used while idle in the second before it, so it counts Python test hosts started through the Store
Python's app execution alias, which start outside the measured process tree. Average cores is CPU time divided
by wall time, peak cores the busiest 240 ms window, and the clock the average `% Processor Performance` of the busy
cores times the 3.6 GHz base clock. Background programs on the machine add to the peak.

| Project | Tool | Mutants | Killed | Timeouts | Wall time | CPU time | Average cores | Peak cores | Clock |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| python-calculator sample | mutate.net, `monitoring` | 65 | 44 | 0 | 2,071 ms | 7.0 s | 3.4 | 7.2 | 4.59 GHz |
| python-calculator sample | mutate.net, `switch` | 65 | 44 | 0 | 1,881 ms | 9.3 s | 4.8 | 10.1 | 4.59 GHz |
| more-itertools 11.2.1 | mutate.net, `monitoring` | 4,766 | 3,418 | 362 | 1,111 s | 9,128 s | 8.2 | 13.4 | 4.50 GHz |
| more-itertools 11.2.1 | mutate.net, `switch` | 4,766 | 3,422 | 358 | 1,614 s | 11,435 s | 7.1 | 12.6 | 4.51 GHz |

- **Calculator rows** are medians of 5 runs after one warm-up run. **more-itertools rows** are one run each; other
  programs kept about 3 cores busy during both (2.9 and 3.5 cores measured idle just before), which the CPU
  figure leaves out but the wall time does not.
- **more-itertools 11.2.1** is the PyPI source release, unchanged: `more_itertools/more.py` and `recipes.py`
  (about 7,300 lines), 765 tests in `tests/` (21,194 subtests), which pytest runs in 12.9 s on Windows and 9.4 s
  under WSL. mutmut ran with `[tool.mutmut] source_paths = ["more_itertools"]` added to `pyproject.toml`.
- **mutate.net** ran on Windows with Python 3.13 (the Microsoft Store build) and pytest 9.2.0, as
  `dotnet-mutate.exe run --project <copy> --output <temp> --no-result-cache --python-coverage <mode>`, with 8 test
  hosts.
- **Function copies.** The engine writes each module- and class-level function twice: an instrumented copy with
  every mutant behind a `__mutate__(id)` switch inside the expression it changes, and the original, with a hook.
  The runtime swaps the instrumented code into the function only while one of that function's mutants is active,
  so the rest of the test run goes at plain speed. Before this, hot loops evaluated many switches and the
  instrumented tests took 2.38x as long as plain ones; the Windows `monitoring` run on more-itertools went from
  1,447 s to 1,111 s and `switch` from 2,040 s to 1,614 s.
- **Coverage modes.** `switch` runs the instrumented copy and records each switch a test evaluates: exact, but
  the coverage step took 85 s, and the per-test times it measures include the switches. `monitoring` runs a plain
  copy under `sys.monitoring` (Python 3.12+; older Pythons fall back to `switch`) with one LINE event per line and
  test, and counts a mutant reached when any line of its statement ran (Python reports a multi-line literal on its
  first line only). Then the test hosts time every passing test once on the instrumented copy, and each mutant's
  time limit grows by what the switches add to its tests. The coverage step, timing included, took 40 s against
  85 s for `switch`. The two modes ended within 4 killed mutants of each other.

## Go next to Gremlins

Same method: whole runs through `bench/Measure-Run.ps1`, start to report, median of 5 runs after one warm-up run,
each tool on its own scratch copy of the module in `%TEMP%`. mutate.net ran as
`dotnet-mutate run --project <copy> --output <temp> --no-result-cache`; Gremlins as `gremlins unleash` in the module
folder, with its defaults. Measured 2026-12-19 with Go 1.27.5 and Gremlins 0.9.2 (the
`github.com/go-gremlins/gremlins` module version; the binary itself reports `dev`).

| Project | Tool | Mutants | Wall time | CPU time (all processes) | Peak memory (all processes) | Processes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| go-calculator sample | mutate.net (`dotnet mutate`) | 21 | 3,063 ms | 4,484 ms | 303 MB | 49 |
| go-calculator sample | Gremlins 0.9.2 | 20 | 7,822 ms | 26.2 s | 1.54 GB | 135 |
| go-udiff 0.4.2 | mutate.net (`dotnet mutate`) | 870 | 88.2 s | 514.8 s | 22.10 GB | 2,148 |
| go-udiff 0.4.2 | Gremlins 0.9.2 (one run) | 861 | 812.2 s | 3,628 s | 54.02 GB | 5,671 |

- go-udiff 0.4.2 (`github.com/aymanbagabas/go-udiff`, four packages, about 2,300 lines of Go, no dependencies) is
  the release as it sits in the local Go module cache, copied unchanged. Its `difftest` tests run the `diff` command,
  so Git for Windows' `usr\bin` was on `PATH` for both tools. The go-calculator sample is `tests/fixtures/go-calculator`.
- Gremlins' mutant count is every mutant it reports: killed, lived, not covered and run timed out.
- Results: on the sample mutate.net killed 16 of 21 (4 survived, 1 not covered), Gremlins killed 15 of 20 (4 lived,
  1 not covered). On go-udiff mutate.net killed 609 of 870 in the run with the median wall time (133 survived,
  58 timeouts, 70 not covered), Gremlins killed 601 of 861 (130 lived, 56 run timed out, 74 not covered).
- **Gremlins on go-udiff is one run, not a median of 5.** The first run took 812 s; the next was still running after
  38 minutes (one mutated `lcs` test at a time spinning until Gremlins' timeout) and was stopped. The calculator rows
  and mutate.net's go-udiff row are medians of 5 runs after one warm-up run.
- On go-udiff both tools run many `go test` processes at once and their peak working sets are large: mutate.net
  runs 8 test hosts, Gremlins runs mutants in parallel workers. Mutants that make the tests loop took each
  tool until its timeout: mutate.net had no hit limit yet.
- The Rust and Python benchmarks were running on the machine at the same time as the go-udiff runs, so those wall
  times vary more (mutate.net 70 to 145 s) and the survived and timeout counts shift a little between runs (56 to
  75 timeouts).
- A Go module that declares `go 1.11` (hako/durafmt) failed under mutate.net then: its generated switch file used a
  `0o` octal literal, which needs Go 1.13 language level. It has no row. The file has no such literals any more.

## F#, preview6 against preview7

preview7 brings the F# mutators level with C# (223, up from 30), so it finds more mutants and type-checks the project
first. Measured 2026-12-22 in a cloud container (4 vCPUs, Ubuntu 24.04, .NET SDK 11.0.101) with Release builds of the
tool from main before and after the change, the default profile and an empty result cache; whole runs from start to report.

| Project | Version | Runs | Mutants | Compile errors | Wall time (median) | Time per mutant |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| `tests/fixtures/fsharp-calculator` | before | 4 | 71 | 1 | 8.2 s | 115 ms |
| | after | 4 | 90 | 0 | 8.9 s | 99 ms |
| The sample 25 times over (50 files, 1,725 lines) | before | 3 | 1,775 | 25 | 38.4 s | 21.6 ms |
| | after | 3 | 2,250 | 0 | 46.7 s | 20.8 ms |

The phases of the last run of each on the larger project:

| Phase | Before | After |
| --- | ---: | ---: |
| Analyze (parse, type-check from preview7, find mutants) | 0.6 s | 3.8 s |
| Compile with fsc | 6.1 s (two builds) | 4.7 s (one build) |
| Coverage pass | 6.1 s | 6.0 s |
| Mutants | 23.7 s | 26.5 s |

The type check costs 2 to 3 s, and about half of that comes back: changes that cannot compile are no longer tried, so
the second compile is gone. The larger project was written by a script that has since been removed, with the project it repeated. No
other F# tool was timed on these two; for Mutato on the F# Calculator see [next to Mutato](#next-to-mutato).

## Linux (WSL 2)

The same projects under Ubuntu 24.04 in WSL 2 on the same machine, measured 2026-12-20 and 2026-12-21. This
machine's `.wslconfig` gives WSL **8 logical processors** (Windows sees 16) and 39 GB of memory, so mutate.net
started 4 test hosts there instead of 8 (C# and F# runs start one per logical processor since preview6).
Toolchains: .NET SDK 11.0.101, Node.js 24.11.1, rustc 1.100.1, Go 1.27.5,
Python 3.14.4 with pytest 9.2.0 (mutmut's virtual environment, also used by mutate.net).

Whole runs go through `bench/measure_run.py`, the Linux counterpart of `Measure-Run.ps1`: it makes itself a child
subreaper so orphaned grandchildren come back to it, kills and reaps whatever is still alive when the command ends,
and takes **CPU time** from `getrusage(RUSAGE_CHILDREN)` (every process of the tree); **peak memory** is the
largest sum of resident sets over the tree, sampled every 20 ms; **processes** are those seen in the samples, so
short-lived ones can be missed and the count is a floor. It also records machine-wide CPU from `/proc/stat`, used for
the Python rows of the README so they compare with Windows' machine-wide figures. A script that has since
been replaced by `bench/run_sample_benchmarks.py` ran every scenario (one warm-up, then 5 measured runs, except where it says
one run) and `bench/summarize_results.py` prints the medians.

| Scenario | Runs | Wall time | CPU time (all processes) | Peak memory (all processes) | Processes (sampled) |
| --- | ---: | ---: | ---: | ---: | ---: |
| C#, Calculator, mutate.net | 5 | 7,449 ms | 12.1 s | 926 MB | 11 |
| C#, Calculator, Stryker.NET 5.2.0 | 5 | 10.4 s | 16.8 s | 884 MB | 18 |
| C#, Mutate.Core, mutate.net | 5 | 16.1 s | 39.1 s | 3.23 GB | 8 |
| C#, Mutate.Core, Stryker.NET 5.2.0 | 5 | 30.7 s | 80.1 s | 7.28 GB | 22 |
| TypeScript on Vitest, mutate.net (Babel engine) | 5 | 7,057 ms | 17.9 s | 1.06 GB | 47 |
| TypeScript on Vitest, mutate.net (Rust engine) | 5 | 7,006 ms | 17.8 s | 1.05 GB | 47 |
| TypeScript on Vitest, StrykerJS 10.2.0 | 5 | 3,491 ms | 12.7 s | 1.42 GB | 14 |
| TypeScript on Jest, mutate.net (Babel engine) | 5 | 7,864 ms | 20.6 s | 1.97 GB | 6 |
| TypeScript on Jest, mutate.net (Rust engine) | 5 | 7,746 ms | 20.5 s | 1.96 GB | 6 |
| TypeScript on Jest, StrykerJS 10.2.0 | 5 | 5,529 ms | 24.8 s | 3.17 GB | 20 |
| rust-calculator, mutate.net | 5 | 440 ms | 0.5 s | 419 MB | 12 |
| rust-calculator, cargo-mutants 27.1.0 `-j 8` | 5 | 3,798 ms | 16.5 s | 3.45 GB | 672 |
| rust-calculator, cargo-mutants 27.1.0 (1 job) | 5 | 15.3 s | 12.0 s | 476 MB | 637 |
| strsim 0.11.1, mutate.net | 5 | 6,287 ms | 32.6 s | 498 MB | 35 |
| strsim 0.11.1, cargo-mutants 27.1.0 `-j 8` | 1 | 68.9 s | 439.7 s | 9.05 GB | 10,152 |
| go-calculator, mutate.net | 5 | 391 ms | 0.6 s | 88 MB | 6 |
| go-calculator, Gremlins 0.9.2 | 5 | 1,285 ms | 5.0 s | 737 MB | 56 |
| go-udiff 0.4.2, mutate.net | 5 | 87.3 s | 375.2 s | 14.00 GB | 312 |
| go-udiff 0.4.2, Gremlins 0.9.2 | 1 | 90.1 s | 621.8 s | 10.71 GB | 4,172 |
| python-calculator, mutate.net `monitoring` | 5 | 837 ms | 1.5 s | 212 MB | 8 |
| python-calculator, mutate.net `switch` | 5 | 792 ms | 1.4 s | 211 MB | 8 |
| python-calculator, mutmut 3.10.0 | 5 | 1,205 ms | 3.2 s | 528 MB | 60 |
| more-itertools 11.2.1, mutate.net `monitoring` | 1 | 2,678 s | 9,646 s | 13.52 GB | 511 |
| more-itertools 11.2.1, mutate.net `switch` | 1 | 3,517 s | 12,920 s | 12.81 GB | 507 |
| more-itertools 11.2.1, mutate.net `monitoring`, `--concurrency 8` | 1 | 1,055 s | 7,472 s | 14.64 GB | 544 |
| more-itertools 11.2.1, mutmut 3.10.0 | 1 | 1,210 s | 6,365 s | 39.91 GB | 5,179 |

- **Mutant counts match Windows** for every mutate.net row, and so do the killed counts on the samples. On
  more-itertools the timeouts differ by up to 50, which moves a few mutants between killed and timeout.
- **Test hosts.** With 4 test hosts mutate.net takes 45 min on more-itertools against mutmut's 20 min (8 workers);
  with `--concurrency 8` it takes 17.6 min. The coverage step alone took 228 s with 4 hosts and 89 s with 8.
- **Process start-up** is much cheaper on Linux, so the tools that start a process per mutant gain most:
  cargo-mutants on strsim 271 s on Windows, 69 s here; Gremlins on go-udiff 812 s against 90 s; StrykerJS is faster
  than mutate.net here on both TypeScript samples. mutate.net starts a process per mutant in Rust and Go too, and gains as much there on
  the small samples: 5.0 times on rust-calculator and 8 times on go-calculator, against 5.8 and 6 times for cargo-mutants and Gremlins.
- **Rust and Go samples** take under half a second: the copies are reused between runs, so the build is cached.
- **mutmut** ran as `mutmut run` with its defaults, the `mutants/` folder removed before each run, and with
  `[tool.mutmut] source_paths = ["more_itertools"]` added to more-itertools' `pyproject.toml`. On Linux it
  forks a process for every mutant; on Windows, where it runs since 3.9.0, it starts a new Python process for each instead.
- **mutmut hangs** on the mutant `more_itertools.more.xǁ_concurrent_teeǁ__next____mutmut_6` (in 2 of 3 earlier runs
  the mutant process kept one core busy for over 20 minutes; its timeout did not stop it). The run in the table had
  a watchdog that killed any mutant process older than 2 minutes.

## FsCheck and CsCheck tests

`tests/fixtures/PropertyBased` (a library of 5 files) with its CsCheck 5.0.2 project (10 tests, every kind CsCheck has) and
its FsCheck 3.6.0 project (6 properties), measured on 2026-12-22 on another machine than the rest of this page: a cloud
container with 4 vCPUs, Ubuntu 24.04, .NET SDK 11.0.101. Release build of the preview7 code, `--no-cache
--no-result-cache`; Stryker.NET with `--test-runner mtp`. Medians of 5 runs after a warm-up run.

| Tests | Tool | Mutants tested | Killed | Survived | Timeouts | Wall time | CPU time | Peak memory |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| CsCheck | mutate.net | 107 | 90 | 17 | 1 | 19.3 s | 52.5 s | 1.04 GB |
| CsCheck | mutate.net, `--exclude-mutator property.*` | 80, timeouts included | – | – | – | 15.3 s | 37.5 s | 914 MB |
| CsCheck | Stryker.NET 5.2.0 | 39 | 33 | 6 | 0 | 16.6 s | 26.9 s | 427 MB |
| FsCheck | mutate.net | 45 (57 not covered) | 39 | 6 | 0 | 9.9 s | 16.9 s | 721 MB |
| FsCheck | mutate.net, `--exclude-mutator property.*` | 32, timeouts included (48 not covered) | – | – | – | 9.1 s | 15.2 s | 703 MB |
| FsCheck | Stryker.NET 5.2.0 | 19 (20 not covered) | 17 | 2 | 0 | 13.5 s | 18.0 s | 394 MB |

- The two rows without `property.*` were saved as a sum of kills and timeouts only, so their outcomes are left out.
- With the `property.*` mutators the CsCheck run is slower than Stryker.NET's (19.3 s against 16.6 s), testing 2.7
  times as many mutants. Without them it is 1.1 times as fast. On the FsCheck project mutate.net is 1.4 times as fast
  with them and 1.5 times without.
- Survivors of the parallel test cost the most: 7 mutants that `SampleParallel` cannot tell from the original take 3 to
  5 s each.
- Every mutant had the same verdict in all 5 runs of each row.
- Stryker.NET warned that 1 CsCheck test fails before any mutant is active and went on without it.

## Whole runs

| Run | Front end | Mutants | Wall time | CPU time (all processes) | Peak memory (all processes) | Tool peak memory | Processes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| C#, Calculator sample, first run (MSBuild load) | `dotnet mutate` | 29 | 6,485 ms | 14.3 s | 708 MB | 183 MB | 15 |
| C#, Calculator sample, first run (MSBuild load) | `mutate.exe` | 29 | 4,791 ms | 12.6 s | 727 MB | 200 MB | 15 |
| C#, Calculator sample, cached compiler inputs | `dotnet mutate` | 29 | 4,417 ms | 11.6 s | 667 MB | 143 MB | 11 |
| C#, Calculator sample, cached compiler inputs | `mutate.exe` | 29 | 3,235 ms | 9,734 ms | 681 MB | 161 MB | 11 |
| C#, Calculator sample, incremental (results reused) | `dotnet mutate` | 29 | 3,338 ms | 3,594 ms | 186 MB | 126 MB | 3 |
| C#, Calculator sample, incremental (results reused) | `mutate.exe` | 29 | 2,153 ms | 2,063 ms | 204 MB | 143 MB | 3 |
| C#, Mutate.Core, no tests | `dotnet mutate` | 547 | 2,109 ms | 4,453 ms | 169 MB | 170 MB | 1 |
| C#, Mutate.Core, no tests | `mutate.exe` | 547 | 1,035 ms | 2,125 ms | 210 MB | 214 MB | 1 |
| C#, Mutate.CSharp, no tests | `dotnet mutate` | 1,668 | 3,252 ms | 8,219 ms | 276 MB | 276 MB | 1 |
| C#, Mutate.CSharp, no tests | `mutate.exe` | 1,668 | 2,221 ms | 5,313 ms | 299 MB | 299 MB | 1 |
| TypeScript on Vitest, Babel engine | `dotnet mutate` | 46 | 8,008 ms | 30.1 s | 1.74 GB | 50.8 MB | 55 |
| TypeScript on Vitest, Rust engine | `dotnet mutate` | 46 | 8,029 ms | 29.4 s | 1.73 GB | 51.1 MB | 64 |
| TypeScript on Jest, Babel engine | `dotnet mutate` | 46 | 9,536 ms | 44.9 s | 3.09 GB | 48.1 MB | 10 |
| TypeScript on Jest, Rust engine | `dotnet mutate` | 46 | 9,611 ms | 44.7 s | 3.08 GB | 48.2 MB | 19 |

## Standalone packages next to the .NET tool

Whole runs of the same commit as the .NET tool (`dotnet-mutate`) and as the standalone program that the installers, apt,
Homebrew and npm carry. Linux container, 4 cores of an Intel Xeon at 2.30 GHz, 2026-12-22; median of 5 runs after a warm-up (fastest to
slowest), alternating the two, with `--no-result-cache`:

| Run | .NET tool | Standalone |
| --- | ---: | ---: |
| C#, Calculator sample | 6.20 s (5.67 to 7.70) | 4.77 s (4.35 to 6.81) |
| TypeScript on Jest | 2.57 s (2.53 to 2.75) | 2.53 s (2.44 to 2.69) |
| Go, go-calculator | 0.41 s (0.41 to 0.44) | 0.36 s (0.33 to 0.37) |

What each one downloads and takes on disk (x64):

| Package | Download | Installed |
| --- | ---: | ---: |
| .NET tool (every platform in one package) | 125 MB | |
| Windows installer | 74 MB | |
| apt, everything | 68 MB | 215 MB |
| apt, C# only | 47 MB | 151 MB |
| apt or npm, JavaScript/TypeScript only | 33 MB, 48 MB | 108 MB |
| apt, JavaScript with Vitest and the HTML report only | 30 MB | 92 MB |

Leaving out a single test runner, framework or reporter saves nothing: their code is shared. The last row is smaller
because it has no test suggestions (15 MB installed).

## Architecture mutants

What the `arch.*` mutants of [architecture tests](architecture-tests.md) cost. **Not the machine above:** a cloud
container with 4 vCPUs, 15 GB, Ubuntu 24.04, .NET SDK 11.0.101, 2026-12-26, a Release build of the preview8 code, one run each with
`--no-result-cache --no-code-coverage` and 4 test hosts. Only the architecture tests ran, so the other mutants of each project are not covered and
cost nothing here but their compilation.

| Mutated project | Tests | Assembly | `arch.*` mutants | Killed | Finding them | Mutant phase | Per mutant | Whole run |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Bank, `Bank.Application` | `Bank.Architecture.Tests` | 305 KB | 250 | 53 | 0.16 s | 64.8 s | 0.26 s | 80.3 s |
| Calculator, `Calculator` | `Calculator.ArchitectureTests` | 24 KB | 1 | 1 | 0.09 s | 0.6 s | 0.59 s | 6.4 s |
| Calculator, `Calculator.Store` | `Calculator.ArchitectureTests` | 16 KB | 4 | 1 | 0.07 s | 0.7 s | 0.18 s | 5.7 s |
| mutate.net, `Mutate.CSharp` | `Mutate.Architecture.Tests` | 620 KB | 133 | 29 | 0.39 s | 33.6 s | 0.25 s | 67.5 s |

- **Per mutant** is the mutant phase divided by the mutants, so with up to 4 test processes at once. Each needs a process of
  its own; an ordinary mutant reuses a warm one. The one mutant of `Calculator` had no other to share the time with.
- Most of them survive because the rules cover a part of the design only. That is what the mutants are for:
  [which rules are missing](architecture-tests.md#three-projects-to-try-it-on).
- Every other mutant phase on this page is without `arch.*` mutants: a project without architecture tests gets none.

## C# phases (`dotnet mutate`, in-process CPU and allocations)

| Phase | Calculator, MSBuild load | Calculator, cached inputs | Mutate.Core | Mutate.CSharp |
| --- | ---: | ---: | ---: | ---: |
| load (msbuild) | 2,300 ms<br>CPU 1,641 ms<br>alloc 17.3 MB | – | – | – |
| bind-refs | 29 ms<br>CPU 31 ms<br>alloc 0.2 MB | 121 ms<br>CPU 109 ms<br>alloc 1.9 MB | 1 ms<br>CPU 0 ms<br>alloc 0.0 MB | 1 ms<br>CPU 0 ms<br>alloc 0.0 MB |
| generate | 541 ms<br>CPU 719 ms<br>alloc 8.8 MB | 558 ms<br>CPU 703 ms<br>alloc 8.7 MB | 290 ms<br>CPU 1,297 ms<br>alloc 27.8 MB | 373 ms<br>CPU 2,281 ms<br>alloc 50.9 MB |
| place | 17 ms<br>CPU 16 ms<br>alloc 0.2 MB | 18 ms<br>CPU 31 ms<br>alloc 0.2 MB | 52 ms<br>CPU 125 ms<br>alloc 4.2 MB | 25 ms<br>CPU 156 ms<br>alloc 12.8 MB |
| emit | 487 ms<br>CPU 734 ms<br>alloc 8.8 MB | 485 ms<br>CPU 734 ms<br>alloc 8.8 MB | 602 ms<br>CPU 1,578 ms<br>alloc 39.2 MB | 1,563 ms<br>CPU 4,281 ms<br>alloc 140 MB |
| coverage | 1,353 ms<br>CPU 438 ms<br>alloc 0.5 MB | 1,354 ms<br>CPU 328 ms<br>alloc 0.5 MB | – | – |
| mutants | 1,096 ms<br>CPU 547 ms<br>alloc 4.0 MB | 1,084 ms<br>CPU 469 ms<br>alloc 4.0 MB | – | – |
| total | 6,376 ms<br>CPU 4,719 ms<br>alloc 58.9 MB | 4,320 ms<br>CPU 3,172 ms<br>alloc 49.0 MB | 2,001 ms<br>CPU 4,422 ms<br>alloc 94.1 MB | 3,133 ms<br>CPU 8,172 ms<br>alloc 238 MB |
| load (cache) | – | 143 ms<br>CPU 219 ms<br>alloc 5.4 MB | 901 ms<br>CPU 1,172 ms<br>alloc 17.7 MB | 955 ms<br>CPU 1,172 ms<br>alloc 20.9 MB |

## C# phases (`mutate.exe`, ReadyToRun)

| Phase | Calculator, MSBuild load | Calculator, cached inputs | Mutate.Core | Mutate.CSharp |
| --- | ---: | ---: | ---: | ---: |
| load (msbuild) | 1,863 ms<br>CPU 1,141 ms<br>alloc 17.2 MB | – | – | – |
| bind-refs | 10 ms<br>CPU 16 ms<br>alloc 0.3 MB | 38 ms<br>CPU 31 ms<br>alloc 1.9 MB | 0 ms<br>CPU 0 ms<br>alloc 0.0 MB | 0 ms<br>CPU 0 ms<br>alloc 0.0 MB |
| generate | 112 ms<br>CPU 125 ms<br>alloc 8.5 MB | 123 ms<br>CPU 172 ms<br>alloc 8.7 MB | 142 ms<br>CPU 531 ms<br>alloc 29.6 MB | 189 ms<br>CPU 1,156 ms<br>alloc 65.0 MB |
| place | 2 ms<br>CPU 0 ms<br>alloc 0.2 MB | 3 ms<br>CPU 0 ms<br>alloc 0.2 MB | 11 ms<br>CPU 31 ms<br>alloc 4.2 MB | 15 ms<br>CPU 94 ms<br>alloc 12.9 MB |
| emit | 113 ms<br>CPU 172 ms<br>alloc 8.8 MB | 120 ms<br>CPU 172 ms<br>alloc 8.8 MB | 367 ms<br>CPU 938 ms<br>alloc 39.8 MB | 1,402 ms<br>CPU 3,406 ms<br>alloc 141 MB |
| coverage | 1,294 ms<br>CPU 328 ms<br>alloc 0.5 MB | 1,300 ms<br>CPU 266 ms<br>alloc 0.5 MB | – | – |
| mutants | 873 ms<br>CPU 484 ms<br>alloc 4.1 MB | 1,067 ms<br>CPU 422 ms<br>alloc 4.1 MB | – | – |
| total | 4,686 ms<br>CPU 2,688 ms<br>alloc 58.4 MB | 3,135 ms<br>CPU 1,594 ms<br>alloc 48.7 MB | 921 ms<br>CPU 2,078 ms<br>alloc 96.7 MB | 2,095 ms<br>CPU 5,250 ms<br>alloc 252 MB |
| load (cache) | – | 63 ms<br>CPU 78 ms<br>alloc 5.4 MB | 318 ms<br>CPU 328 ms<br>alloc 18.0 MB | 397 ms<br>CPU 500 ms<br>alloc 20.9 MB |

## JavaScript/TypeScript phases (`dotnet mutate`, in-process CPU and allocations)

| Phase | Vitest, Babel | Vitest, Rust | Jest, Babel | Jest, Rust |
| --- | ---: | ---: | ---: | ---: |
| analyze | 189 ms<br>CPU 31 ms<br>alloc 0.2 MB | 186 ms<br>CPU 31 ms<br>alloc 0.2 MB | 183 ms<br>CPU 16 ms<br>alloc 0.3 MB | 178 ms<br>CPU 31 ms<br>alloc 0.2 MB |
| coverage | 717 ms<br>CPU 78 ms<br>alloc 0.2 MB | 711 ms<br>CPU 47 ms<br>alloc 0.2 MB | 1,420 ms<br>CPU 62 ms<br>alloc 0.2 MB | 1,408 ms<br>CPU 47 ms<br>alloc 0.2 MB |
| mutants | 6,887 ms<br>CPU 547 ms<br>alloc 10.3 MB | 6,917 ms<br>CPU 625 ms<br>alloc 10.3 MB | 7,657 ms<br>CPU 484 ms<br>alloc 5.6 MB | 7,732 ms<br>CPU 438 ms<br>alloc 5.5 MB |
| total | 7,923 ms<br>CPU 844 ms<br>alloc 11.9 MB | 7,942 ms<br>CPU 844 ms<br>alloc 11.9 MB | 9,409 ms<br>CPU 750 ms<br>alloc 7.1 MB | 9,496 ms<br>CPU 734 ms<br>alloc 7.0 MB |

## The engines alone: find, analyze and place every mutant

| Corpus | Engine | Mutants | Identify mutants | Place mutants | Wall time (process) | CPU time | Allocated | Allocations | Peak working set | Peak committed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Vitest 5 `dist/` (65 files) | Babel (Node.js) | 83,098 | 38.2 s | 2,184 ms | 41.4 s | 46.6 s | 9.93 GB | – | 1.21 GB | 1.29 GB |
| Vitest 5 `dist/` (65 files) | Rust (oxc) | 83,098 | 605 ms | 399 ms | 1,341 ms | 1,313 ms | 1.07 GB | 11,011,747 | 249 MB | 275 MB |
| Calculator sample (1 file) | Babel (Node.js) | 46 | 23 ms | 7 ms | 212 ms | 203 ms | 24.7 MB | – | 69.5 MB | 50.0 MB |
| Calculator sample (1 file) | Rust (oxc) | 46 | 1 ms | 0 ms | 20 ms | 16 ms | 0.6 MB | 7,832 | ended before the first sample | 1.0 MB |

## Report formats

What each reporter costs on one large report, new with the `toon` and `pdf` reporters of 1.0.0-preview7: `src/Mutate.Core`
at commit b727f7d, 2,623 mutants, 942 of them undetected. 22 Dec 2026, a 4 vCPU Linux container (Xeon, 2.3 GHz), .NET
11.0.1, Release build. Each format was written 21 times in one process; "first" includes the JIT, the median is of the
other 20. The range is over two such processes.

| Reporter | First write | Median write | File |
| --- | ---: | ---: | ---: |
| `json` | 36 to 41 ms | 23 to 28 ms | 2,587 KB |
| `html` | 35 to 58 ms | 17 to 23 ms | 1,799 KB |
| `markdown` | 15 ms | under 1 ms | 7 KB |
| `stryker` | 48 to 57 ms | 28 to 31 ms | 1,748 KB |
| `toon` | 94 to 126 ms | 52 to 60 ms | 640 KB |
| `pdf` | 77 to 87 ms | 50 to 56 ms | 143 KB (84 pages) |

The same report as a language model sees it, in tokens of the o200k_base encoding (js-tiktoken). Other models split text
differently, so read the ratios, not the counts.

| Form | Size | Tokens | TOON has |
| --- | ---: | ---: | ---: |
| `mutate-report.json` (more fields: keys, spans, timings) | 2,587 KB | 648,337 | 73% fewer |
| The TOON report's data as indented JSON | 1,455 KB | 336,234 | 48% fewer |
| The TOON report's data as JSON without spaces | 923 KB | 247,076 | 29% fewer |
| `mutate-report.toon` | 640 KB | 174,288 | |

## Code coverage in the reports

What measuring line, branch and method coverage adds to a run (`--no-code-coverage` leaves it out). 25 Dec 2026, a 4 vCPU Linux container, .NET 11.0.1,
Release build, unit tests, three runs each in turn, a new output folder each time; medians, and all three wall times.

| Project | Coverage | Wall time | All three | CPU time (user) |
| --- | --- | ---: | --- | ---: |
| Calculator (C#, 556 mutants) | on | 7.24 s | 7.22, 7.24, 7.75 s | 20.2 s |
| Calculator (C#, 556 mutants) | off | 7.46 s | 6.92, 7.46, 7.58 s | 18.9 s |
| Bank.Application (3,449 mutants) | on | 8.58 s | 8.46, 8.58, 9.72 s | 22.4 s |
| Bank.Application (3,449 mutants) | off | 8.58 s | 8.55, 8.58, 8.77 s | 21.2 s |

The wall times do not differ by more than the runs do among themselves. The CPU time is 5 to 7% higher.

The other languages, on the Calculator with its unit and integration tests, measured the same day in the same container, in turn, a new output folder each
time. Medians of 3 runs, 2 for TypeScript; CPU time is user and system. The rows compare only with and without coverage: the other tables on this page come from other
containers.

| Calculator | Wall time, on | Wall time, off | CPU time, on | CPU time, off |
| --- | ---: | ---: | ---: | ---: |
| Go | 0.91 s | 0.87 s | 1.6 s | 1.4 s |
| Rust | 6.62 s | 6.54 s | 14.9 s | 13.8 s |
| Python | 9.23 s | 9.18 s | 20.4 s | 20.2 s |
| TypeScript, Vitest | 49.8 s | 49.7 s | 110.8 s | 108.2 s |
| Java, Maven | 12.0 s | 11.5 s | 32.2 s | 28.2 s |
| PHP, Xdebug | 9.05 s | 8.42 s | 22.2 s | 15.6 s |
| C, GCC | 1.62 s | 1.50 s | 3.5 s | 2.7 s |
| C++, GCC, first run | 25.2 s | 18.3 s | 82.1 s | 43.7 s |
| C++, GCC, output folder kept | 12.5 s | 12.3 s | not measured | not measured |

C++ is the one that costs much, and only on a first run: the code is compiled a second time with the compiler's coverage switched on, next to the build with the
mutants. Later runs compile only what changed.

## Build times

| Build | Wall time | CPU time | Peak memory | Processes |
| --- | ---: | ---: | ---: | ---: |
| .NET solution, clean (`dotnet build -c Release`) | 19.3 s | 181.1 s | 3.27 GB | 69 |
| .NET solution, nothing changed | 5,532 ms | 50.2 s | 1.80 GB | 31 |
| Rust engine, clean (`cargo build --release`) | 62.5 s | 239.7 s | 1.66 GB | 171 |
| Rust engine, nothing changed | 336 ms | 313 ms | 48.4 MB | 2 |
| Node engine bundle (`npm run build`, esbuild) | 631 ms | 688 ms | 184 MB | 5 |
| Standalone `mutate.exe` (`dotnet publish`, ReadyToRun, single file) | 64.2 s | 422.2 s | 6.52 GB | 19 |

## The dashboard

Measured on another machine than the rest of this page: a cloud container with 4 vCPUs on Ubuntu 24.04 and Docker
29.10 (`vfs` storage driver). Median of 7 starts, from the command to the first answer of `GET /health`, with an
almost empty database. Memory is the resident set right after that.

| | Size | Start | Memory, idle |
| --- | ---: | ---: | ---: |
| systemd service (self-contained, linux-x64) | 107 MB unpacked, 48 MB as `.tar.gz` | 478 ms (`service start`) | 78 MB |
| Windows service (self-contained, win-x64), on a Windows 11 PC | 113 MB unpacked, 49 MB as `.zip` | 451 ms, median of 5; `service start` then waits 2 s more | 62 MB working set |
| Container (linux/amd64) | 133 MB (313 MB in preview6) | 546 ms (`docker run`) | 78 MB |

## TUnit and faster test requests (preview7)

Measured 2026-12-22 in a cloud container (4 vCPUs, 2.1 GHz Xeon, Ubuntu 24.04, .NET SDK 11.0.101), not on the machine
above. TUnit next to the other test frameworks is in [one project, every kind of .NET test](#one-project-every-kind-of-net-test).
"With the change" is a Release build with the TUnit work and "before" one of the commit it started from (b727f7d). One
run at a time through `bench/measure_run.py`, the tools taking turns, each run from clean build output with `--no-cache
--no-result-cache`; medians of 5 runs after a warm-up unless a row says otherwise. Raw runs:
`bench/results/2026-12-22-tunit-linux.jsonl`.

What the [40 ms per test request](performance.md#delayed-acknowledgements-on-linux) saved, on xUnit v3 projects. The
time per mutant is host time; a run has several hosts:

| Project | Build | Runs | Wall time | Hosts | Per surviving mutant | Per killed mutant | Peak memory |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator (7 tests) | before | 5 | 6.6 s | 4 | 42 ms | 61 ms | 612 MB |
| Calculator | with the change | 5 | 6.6 s | 4 | 7 ms | 29 ms | 610 MB |
| Mutate.Core (176 tests) | before | 3 | 50.6 s | 8 | 112 ms | 64 ms | 2.30 GB |
| Mutate.Core | with the change | 3 | 52.1 s | 6 | 73 ms | 42 ms | 1.85 GB |
| Mutate.Core, `--concurrency 4` | before | 2 | 71.9 s | 4 | | | |
| Mutate.Core, `--concurrency 4` | with the change | 2 | 54.5 s | 4 | | | |
| Bank.Application (368 tests) | before | 2 | 195.7 s | auto | 1,023 ms | 120 ms | 2.03 GB |
| Bank.Application | with the change | 2 | 195.7 s | auto | 1,005 ms | 100 ms | 1.90 GB |

With the automatic host count, whole runs did not get faster. The differences above are within what runs vary by.
