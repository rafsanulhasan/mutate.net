# Benchmarks

How long mutate.net takes, what it allocates and how much CPU and memory it uses, for C# and for
JavaScript/TypeScript (with the Babel engine and with the Rust engine), next to Stryker.NET and StrykerJS on the same
projects. The README has the summary; this page has every number.

## Test machine

| Part | Spec |
| --- | --- |
| CPU | Intel Core i7-11700K (11th gen), 8 cores / 16 threads, 3.6 GHz base |
| Memory | 80 GB DDR4-3200 (2 x 32 GB + 1 x 16 GB) |
| Storage | NVMe SSDs; the repository and the temp folders are on a WD PC SN740 512 GB |
| Motherboard | MSI MEG Z590 ACE |
| OS | Windows 11 Pro, build 26300 |
| Tools | .NET SDK 11.0.101, Node.js 24.11.1, rustc 1.100.1, Stryker.NET 5.2.0, StrykerJS 10.2.0 |

Nothing else heavy ran during the measurements. Absolute times will differ on other machines; the ratios between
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
  and no type checker, as mutate.net does not type-check either.

Measured 2026-12-19 on 11th Gen Intel(R) Core(TM) i7-11700K @ 3.60GHz (8 cores / 16 threads), 80 GB RAM, Microsoft Windows 11 Pro 10.0.26300.0; .NET SDK 11.0.101, Node.js v24.11.1, rustc 1.100.1 (20ddd0171 2026-11-25). Median of 5 runs after one warm-up run.

## Next to Stryker.NET and StrykerJS

Same projects, same tests, whole runs from start to report, median of 5 runs after one warm-up run. The tools
generate different mutants (their mutator sets differ), so the mutant counts differ too.

| Project | Tool | Mutants | Wall time | CPU time (all processes) | Peak memory (all processes) | Processes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| C#, Calculator sample | mutate.net (`dotnet mutate`, MSBuild load) | 15 | 5,969 ms | 12.9 s | 652 MB | 14 |
| C#, Calculator sample | Stryker.NET 5.2.0 | 26 | 10.3 s | 21.6 s | 703 MB | 42 |
| C#, Mutate.Core with its 30 tests | mutate.net (`dotnet mutate`) | 273 | 5,589 ms | 18.7 s | 794 MB | 10 |
| C#, Mutate.Core with its 30 tests | Stryker.NET 5.2.0 | 534 | 28.5 s | 70.4 s | 6.90 GB | 48 |
| TypeScript on Vitest | mutate.net (Babel engine) | 34 | 7,704 ms | 27.7 s | 1.72 GB | 48 |
| TypeScript on Vitest | mutate.net (Rust engine) | 34 | 7,675 ms | 27.3 s | 1.71 GB | 57 |
| TypeScript on Vitest | StrykerJS 10.2.0 | 45 | 8,859 ms | 25.2 s | 1.41 GB | 34 |
| TypeScript on Jest | mutate.net (Babel engine) | 34 | 9,592 ms | 42.2 s | 3.09 GB | 10 |
| TypeScript on Jest | mutate.net (Rust engine) | 34 | 9,443 ms | 41.8 s | 3.06 GB | 19 |
| TypeScript on Jest | StrykerJS 10.2.0 | 45 | 13.9 s | 87.8 s | 5.91 GB | 52 |

- On Mutate.Core, mutate.net reused its cached compiler inputs but not earlier results (`--no-result-cache`); the
  test project targets two frameworks, so it ran with `--property TargetFramework=net11.0`. Scores: mutate.net
  37.7 %, Stryker.NET 41.3 %.
- On the small samples most of the time is starting test hosts and running the baseline, so the gap is smaller.
- The Stryker runs are in `bench/results/2026-12-19-stryker.json`. StrykerJS ran in copies of the samples with
  `@stryker-mutator/core` and the matching runner plugin installed; the samples themselves were not changed.

## Whole runs

| Run | Front end | Mutants | Wall time | CPU time (all processes) | Peak memory (all processes) | Tool peak memory | Processes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| C#, Calculator sample, first run (MSBuild load) | `dotnet mutate` | 15 | 5,969 ms | 12.9 s | 652 MB | 182 MB | 14 |
| C#, Calculator sample, first run (MSBuild load) | `mutate.exe` | 15 | 4,706 ms | 11.3 s | 680 MB | 199 MB | 14 |
| C#, Calculator sample, cached compiler inputs | `dotnet mutate` | 15 | 3,986 ms | 10.2 s | 613 MB | 128 MB | 10 |
| C#, Calculator sample, cached compiler inputs | `mutate.exe` | 15 | 2,961 ms | 8,969 ms | 625 MB | 147 MB | 10 |
| C#, Calculator sample, incremental (results reused) | `dotnet mutate` | 15 | 3,219 ms | 3,500 ms | 184 MB | 124 MB | 3 |
| C#, Calculator sample, incremental (results reused) | `mutate.exe` | 15 | 2,080 ms | 2,000 ms | 201 MB | 142 MB | 3 |
| C#, Mutate.Core, no tests | `dotnet mutate` | 273 | 1,997 ms | 4,313 ms | 161 MB | 161 MB | 1 |
| C#, Mutate.Core, no tests | `mutate.exe` | 273 | 976 ms | 1,875 ms | 202 MB | 206 MB | 1 |
| C#, Mutate.CSharp, no tests | `dotnet mutate` | 588 | 5,498 ms | 12.0 s | 371 MB | 283 MB | 5 |
| C#, Mutate.CSharp, no tests | `mutate.exe` | 588 | 4,197 ms | 8,563 ms | 417 MB | 328 MB | 5 |
| TypeScript on Vitest, Babel engine | `dotnet mutate` | 34 | 7,704 ms | 27.7 s | 1.72 GB | 50.8 MB | 48 |
| TypeScript on Vitest, Rust engine | `dotnet mutate` | 34 | 7,675 ms | 27.3 s | 1.71 GB | 50.9 MB | 57 |
| TypeScript on Jest, Babel engine | `dotnet mutate` | 34 | 9,592 ms | 42.2 s | 3.09 GB | 48.0 MB | 10 |
| TypeScript on Jest, Rust engine | `dotnet mutate` | 34 | 9,443 ms | 41.8 s | 3.06 GB | 47.7 MB | 19 |

## C# phases (`dotnet mutate`, in-process CPU and allocations)

| Phase | Calculator, MSBuild load | Calculator, cached inputs | Mutate.Core | Mutate.CSharp |
| --- | ---: | ---: | ---: | ---: |
| load (msbuild) | 2,210 ms<br>CPU 1,594 ms<br>alloc 17.2 MB | – | – | 2,751 ms<br>CPU 1,578 ms<br>alloc 31.0 MB |
| bind-refs | 25 ms<br>CPU 31 ms<br>alloc 0.3 MB | 112 ms<br>CPU 109 ms<br>alloc 1.9 MB | 1 ms<br>CPU 0 ms<br>alloc 0.0 MB | 0 ms<br>CPU 0 ms<br>alloc 0.0 MB |
| generate | 534 ms<br>CPU 656 ms<br>alloc 7.9 MB | 548 ms<br>CPU 625 ms<br>alloc 7.9 MB | 256 ms<br>CPU 1,156 ms<br>alloc 27.3 MB | 236 ms<br>CPU 1,438 ms<br>alloc 54.4 MB |
| place | 17 ms<br>CPU 16 ms<br>alloc 0.1 MB | 16 ms<br>CPU 16 ms<br>alloc 0.2 MB | 19 ms<br>CPU 109 ms<br>alloc 2.6 MB | 13 ms<br>CPU 78 ms<br>alloc 5.4 MB |
| emit | 466 ms<br>CPU 703 ms<br>alloc 8.9 MB | 473 ms<br>CPU 719 ms<br>alloc 9.0 MB | 607 ms<br>CPU 1,719 ms<br>alloc 36.0 MB | 534 ms<br>CPU 1,703 ms<br>alloc 39.1 MB |
| coverage | 1,309 ms<br>CPU 406 ms<br>alloc 0.5 MB | 1,299 ms<br>CPU 344 ms<br>alloc 0.5 MB | – | – |
| mutants | 785 ms<br>CPU 391 ms<br>alloc 1.3 MB | 777 ms<br>CPU 359 ms<br>alloc 1.3 MB | – | – |
| total | 5,868 ms<br>CPU 4,391 ms<br>alloc 54.9 MB | 3,893 ms<br>CPU 3,016 ms<br>alloc 45.1 MB | 1,891 ms<br>CPU 4,266 ms<br>alloc 87.3 MB | 5,382 ms<br>CPU 10.4 s<br>alloc 263 MB |
| load (cache) | – | 138 ms<br>CPU 203 ms<br>alloc 5.4 MB | 863 ms<br>CPU 1,062 ms<br>alloc 17.7 MB | – |

## C# phases (`mutate.exe`, ReadyToRun)

| Phase | Calculator, MSBuild load | Calculator, cached inputs | Mutate.Core | Mutate.CSharp |
| --- | ---: | ---: | ---: | ---: |
| load (msbuild) | 1,862 ms<br>CPU 1,141 ms<br>alloc 17.2 MB | – | – | 2,547 ms<br>CPU 1,438 ms<br>alloc 31.1 MB |
| bind-refs | 10 ms<br>CPU 0 ms<br>alloc 0.3 MB | 40 ms<br>CPU 47 ms<br>alloc 1.9 MB | 0 ms<br>CPU 0 ms<br>alloc 0.0 MB | 0 ms<br>CPU 0 ms<br>alloc 0.0 MB |
| generate | 107 ms<br>CPU 156 ms<br>alloc 7.7 MB | 122 ms<br>CPU 156 ms<br>alloc 7.9 MB | 130 ms<br>CPU 422 ms<br>alloc 28.4 MB | 207 ms<br>CPU 1,016 ms<br>alloc 55.7 MB |
| place | 2 ms<br>CPU 0 ms<br>alloc 0.1 MB | 3 ms<br>CPU 0 ms<br>alloc 0.2 MB | 8 ms<br>CPU 16 ms<br>alloc 2.6 MB | 8 ms<br>CPU 0 ms<br>alloc 5.4 MB |
| emit | 114 ms<br>CPU 156 ms<br>alloc 8.9 MB | 123 ms<br>CPU 156 ms<br>alloc 8.9 MB | 357 ms<br>CPU 844 ms<br>alloc 36.5 MB | 298 ms<br>CPU 1,188 ms<br>alloc 39.0 MB |
| coverage | 1,265 ms<br>CPU 297 ms<br>alloc 0.5 MB | 1,287 ms<br>CPU 266 ms<br>alloc 0.5 MB | – | – |
| mutants | 795 ms<br>CPU 391 ms<br>alloc 1.4 MB | 816 ms<br>CPU 328 ms<br>alloc 1.4 MB | – | – |
| total | 4,603 ms<br>CPU 2,797 ms<br>alloc 54.9 MB | 2,860 ms<br>CPU 1,516 ms<br>alloc 45.5 MB | 867 ms<br>CPU 1,844 ms<br>alloc 88.8 MB | 4,075 ms<br>CPU 7,047 ms<br>alloc 276 MB |
| load (cache) | – | 67 ms<br>CPU 78 ms<br>alloc 5.4 MB | 305 ms<br>CPU 406 ms<br>alloc 18.1 MB | – |

## JavaScript/TypeScript phases (`dotnet mutate`, in-process CPU and allocations)

| Phase | Vitest, Babel | Vitest, Rust | Jest, Babel | Jest, Rust |
| --- | ---: | ---: | ---: | ---: |
| analyze | 182 ms<br>CPU 16 ms<br>alloc 0.2 MB | 178 ms<br>CPU 16 ms<br>alloc 0.2 MB | 183 ms<br>CPU 31 ms<br>alloc 0.2 MB | 182 ms<br>CPU 31 ms<br>alloc 0.2 MB |
| coverage | 696 ms<br>CPU 31 ms<br>alloc 0.2 MB | 705 ms<br>CPU 31 ms<br>alloc 0.2 MB | 1,444 ms<br>CPU 47 ms<br>alloc 0.2 MB | 1,396 ms<br>CPU 47 ms<br>alloc 0.2 MB |
| mutants | 6,582 ms<br>CPU 531 ms<br>alloc 10.2 MB | 6,564 ms<br>CPU 469 ms<br>alloc 10.4 MB | 7,742 ms<br>CPU 406 ms<br>alloc 5.5 MB | 7,658 ms<br>CPU 438 ms<br>alloc 5.4 MB |
| total | 7,621 ms<br>CPU 734 ms<br>alloc 11.7 MB | 7,593 ms<br>CPU 734 ms<br>alloc 11.8 MB | 9,505 ms<br>CPU 688 ms<br>alloc 7.0 MB | 9,359 ms<br>CPU 656 ms<br>alloc 6.9 MB |

## The engines alone: find, analyze and place every mutant

| Corpus | Engine | Mutants | Identify mutants | Place mutants | Wall time (process) | CPU time | Allocated | Allocations | Peak working set | Peak committed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Vitest 5 `dist/` (65 files) | Babel (Node.js) | 52,020 | 21.7 s | 1,131 ms | 23.5 s | 27.0 s | 5.75 GB | – | 754 MB | 835 MB |
| Vitest 5 `dist/` (65 files) | Rust (oxc) | 52,020 | 427 ms | 225 ms | 856 ms | 844 ms | 555 MB | 7,317,283 | 154 MB | 164 MB |
| Calculator sample (1 file) | Babel (Node.js) | 34 | 21 ms | 7 ms | 201 ms | 219 ms | 24.4 MB | – | 68.4 MB | 49.7 MB |
| Calculator sample (1 file) | Rust (oxc) | 34 | 1 ms | 0 ms | 18 ms | 16 ms | 0.6 MB | 6,715 | ended before the first sample | 1.0 MB |

## Build times

| Build | Wall time | CPU time | Peak memory | Processes |
| --- | ---: | ---: | ---: | ---: |
| .NET solution, clean (`dotnet build -c Release`) | 19.3 s | 181.1 s | 3.27 GB | 69 |
| .NET solution, nothing changed | 5,532 ms | 50.2 s | 1.80 GB | 31 |
| Rust engine, clean (`cargo build --release`) | 62.5 s | 239.7 s | 1.66 GB | 171 |
| Rust engine, nothing changed | 336 ms | 313 ms | 48.4 MB | 2 |
| Node engine bundle (`npm run build`, esbuild) | 631 ms | 688 ms | 184 MB | 5 |
| Standalone `mutate.exe` (`dotnet publish`, ReadyToRun, single file) | 64.2 s | 422.2 s | 6.52 GB | 19 |
