# mutate.net

A fast mutation testing tool for .NET, JavaScript/TypeScript, Rust, Go and Python. It aims to finish a typical run several
times faster than existing tools: it places every mutant in the code at once, runs only the tests that cover
each mutant, keeps test hosts warm and reuses results across runs. C# is built on Roslyn; JavaScript and
TypeScript (with Vitest or Jest) on oxc, in Rust, with Babel as the fallback; Rust on syn and cargo; Go on go/types;
Python on tree-sitter and pytest. All of them sit behind the same language-neutral core and the same command.

> **Status: 1.0.0-preview1.** mutate.net loads a C# project, compiles every mutant into one assembly,
> records which tests reach each mutant, and runs only those tests against it in warm
> Microsoft.Testing.Platform (MTP) test hosts. Test projects must run on MTP (xUnit v3, MSTest, NUnit or TUnit).
> JavaScript and TypeScript projects run on warm Vitest or Jest processes: point `--project` at a `package.json`.
> Rust packages build their tests once and run each test binary per mutant: point it at a `Cargo.toml`.
> Go modules do the same with `go test -c`: point it at a `go.mod`.
> Python projects run on warm pytest workers: point it at a `pyproject.toml`.
> See [docs/milestones/m4.md](docs/milestones/m4.md), [m5](docs/milestones/m5.md), [m7](docs/milestones/m7.md), [m8](docs/milestones/m8.md) and [m9](docs/milestones/m9.md).

## Install

mutate.net ships on NuGet as the `dotnet-mutate` .NET tool (needs the .NET 10 or .NET 11 runtime). The package
carries the native engines for Windows x64, Linux x64/arm64 and macOS x64/arm64 (Go also on Windows arm64).

```powershell
dotnet tool install --global dotnet-mutate --prerelease
dotnet mutate run --project src/MyLib/MyLib.csproj
```

Or per repository: `dotnet new tool-manifest`, then `dotnet tool install dotnet-mutate --prerelease`.

Releases are published by the [Release workflow](.github/workflows/release.yml) with nuget.org Trusted Publishing
(no stored API key): push a `v*` tag or run it by hand. To build the package locally, run `build/pack.sh`
(it cross-builds the engines for every platform; see the script for what it needs).

## Quick start

Requires the .NET 10 or .NET 11 runtime. The repository builds with the .NET 11 SDK (pinned in `global.json`).

```powershell
dotnet build mutate.net.slnx
dotnet build samples/samples.slnx
dotnet run --project src/Mutate.Tool -f net11.0 -- run --project samples/Calculator/Calculator.csproj
```

Output:

```text
Project   Calculator
Mutants   15: 7 killed, 2 survived, 0 timeout, 6 no coverage, 0 runtime errors, 0 compile errors, 0 ignored
Score     46.7% (covered code: 77.8%)
Tests     6, 9 mutants tested

Survived:
  Calculator.cs:21  value < min -> value <= min  (rel.lt-to-le)
  Calculator.cs:26  value > max -> value >= max  (rel.gt-to-ge)
...
Report            samples/Calculator/.mutate/mutate-report.json
```

Test projects are found automatically (the projects that reference the one being mutated) or given with
`--test-project`. Each run also writes an HTML report (`--reporter json,html,markdown` picks the formats) and
a result cache: the next run reuses a mutant's verdict when the mutant and the tests that cover it are
unchanged, and `--since <git-ref>` tests only what changed. See [docs/milestones/m3.md](docs/milestones/m3.md). `--no-test` stops after building the mutated assembly. Loading the project takes about 2 s
the first time; repeat runs reuse cached compiler inputs. Pass `--no-cache` to force a full load.

For JavaScript or TypeScript (Node.js 20+, and Vitest 5+ or Jest 30+ in the project; `samples/jest-calculator` is the Jest twin):

```powershell
cd samples/js-calculator
npm ci
dotnet run --project ../../src/Mutate.Tool -f net11.0 -- run --project .
```

For Rust (cargo on the PATH or in `~/.cargo/bin`):

```powershell
cd samples/rust-calculator
dotnet run --project ../../src/Mutate.Tool -f net11.0 -- run --project .
```

For Go (Go 1.24 or later):

```powershell
cd samples/go-calculator
dotnet run --project ../../src/Mutate.Tool -f net11.0 -- run --project .
```

For Python (3.10 or later, with pytest in the project's `.venv` or in the `python` on the PATH; `MUTATE_PYTHON`
picks another):

```powershell
cd samples/python-calculator
dotnet run --project ../../src/Mutate.Tool -f net11.0 -- run --project .
```

Commands: `run` (default), `list-mutators`, `init` (writes `mutate.json`). Run with `--help` for every option.
Options can also come from `mutate.json`; the command line wins.

```json
{
  "project": "src/MyLib/MyLib.csproj",
  "output": ".mutate",
  "mutate": ["**/*.cs", "!**/Migrations/**"],
  "excludeMutators": ["string.*"],
  "msBuildProperties": { "Configuration": "Debug" },
  "testProjects": ["tests/MyLib.Tests/MyLib.Tests.csproj"],
  "concurrency": 4,
  "timeoutFactor": 1.5,
  "timeoutMs": 5000,
  "reporters": ["json", "html", "markdown"],
  "since": "main",
  "testRunner": "vitest",
  "jsEngine": "rust",
  "pythonCoverage": "monitoring"
}
```

Suppress mutants on the next line with a reviewable comment:

```csharp
// mutate-disable-next-line arith.* -- overflow is covered by the checked context tests
int total = a + b;
```

## How it works

1. **Load.** The first run uses MSBuildWorkspace, which runs a design-time build and returns the real
   compiler inputs (references, defines, analyzers, source-generator output). Those inputs are cached in
   `obj/mutate/`, so later runs rebuild the compilation directly and skip MSBuild (1.9 s down to 65 ms on
   the sample) until the project's build inputs or file list change. See [docs/performance.md](docs/performance.md).
2. **Generate.** Each file is walked once, in parallel. Mutators are looked up by syntax kind, so a node costs
   one table lookup. Every candidate is type-checked by speculative binding before it is kept, and code
   that must stay constant (attributes, `const`, case labels, patterns, default values) is skipped up front.
3. **Place (schemata).** Each mutated expression becomes
   `(MutantControl.Is(17) ? (a - b) : MutantControl.Is(18) ? (...) : (a + b))`; statements become
   `if/else` chains. Sites nest, so one compile holds every mutant.
4. **Emit, rolling back only what fails.** The mutated compilation is emitted once. If that fails, each
   compile error is traced to the mutant whose branch or site contains it (or, failing that, the enclosing
   member); only those mutants are dropped and marked `CompileError`, and the emit is retried. A small runtime class
   (`MutateNet.Runtime.MutantControl`) is compiled in from source, so the project needs no new package.
   It reads the active mutant from a small memory-mapped control file (`MUTATE_CONTROL_FILE`) and can record
   which mutants a test reaches.
5. **Cover.** The test project is built, copied to a sandbox with the mutated assembly in its place, and
   started in MTP server mode. Each test runs once on its own with no mutant active, and the control file
   records which mutants it reached. A failing test here stops the run.
6. **Test.** Mutants no test reaches are `NoCoverage`. For the rest, a pool of warm hosts runs only the
   covering tests, fastest first, and stops at the first failure. Switching mutants is a write to the control
   file, so hosts never restart. A mutant that runs past its time limit (baseline × 1.5 + 5 s) is a `Timeout`
   and its host is replaced. Mutants in code that runs once per process (static constructors, static field
   and property initializers) run every test in a fresh host that has the mutant active from the start.

Every mutant gets a **stable key**: a hash of the file, the enclosing type and member, the member's tokens
(not its formatting), the mutator and the mutant's token position. Reformatting or editing another member
leaves the key unchanged, which is what the result cache in milestone 3 builds on.

## Mutators

`dotnet mutate list-mutators` prints all of them. The C# set covers what Stryker.NET mutates, and more:

| Group | Examples |
| --- | --- |
| Arithmetic | `+` ↔ `-`, `*` ↔ `/`, `%` → `*` |
| Relational and equality | `<` → `<=` and `>=`, `==` ↔ `!=` |
| Logical and bitwise | `&&` ↔ `\|\|`, `!x` → `x`, `&` ↔ `\|`, `<<` ↔ `>>` |
| Conditions | the condition of `if`, `while`, `do`, `for` and `?:` → `true`, `false`, `!(condition)` |
| Unary | `++` ↔ `--` (also in `for` incrementors), `-x` → `x`, `~x` → `x` |
| Assignment | `+=` ↔ `-=`, `*=` ↔ `/=`, `??=` → `=` |
| Null | `a ?? b` → `a`, `b` or `b ?? a` |
| Patterns | `x is P` ↔ `x is not P`, `and` ↔ `or` |
| Boolean | `true` ↔ `false` |
| String | `"text"` → `""`, `""` → `"mutate.net"`, `$"..."` → `""`, `string.Empty` → `"mutate.net"`, `StartsWith` ↔ `EndsWith`, `ToUpper` ↔ `ToLower`, `PadLeft` ↔ `PadRight`, ... |
| Math | `Floor` ↔ `Ceiling`, `Min` ↔ `Max`, `Sin` ↔ `Cos`, `Exp` ↔ `Log`, ... |
| LINQ | `First` ↔ `Last`, `First` → `FirstOrDefault`, `Any` ↔ `All`, `OrderBy` ↔ `OrderByDescending`, `Skip` ↔ `Take`, `Sum` → `Max`, remove `Distinct()`, ... |
| Initializers | `new T { A = 1 }` → `new T { }`, `new List<int> { 1, 2 }` → `new List<int> { }` |
| Statements | remove a call, assignment, increment or await; remove `return;`, `throw`, `break`, `continue`; `break` ↔ `continue` |
| Blocks | empty a method, accessor or local function body (`return default` when it returns a value), and the body of an `if`, `else`, loop or `try` |
| Async | `x.ConfigureAwait(false)` → resume on the caller's context, `x.ConfigureAwait(true)` → resume off it, both made testable (below) |

A mutant that stops the code compiling (a variable read before it is assigned, say) is found by compiling it on
its own, and only that mutant is dropped.

`ConfigureAwait(false)` → `true` is a mutant Stryker.NET makes that no test can kill reliably: resuming on the
caller's context only matters when a SynchronizationContext is present, and only when the task is still running
at the await. mutate.net's `async.configure-await-capture` mutant instead behaves as the code would for the caller
`ConfigureAwait(false)` protects, one that blocks on a single-threaded context while the task runs: the await
completes as the task does, with its result or its exception, then fails as that caller would deadlock. Any test
that reaches the await kills it, with the same result on every run; the plain flag flip is not made.

`ConfigureAwait(true)` → `false` has the same problem the other way round: it only shows when the await captures a
context (a SynchronizationContext or a non-default TaskScheduler), and then only when the task is still running,
since a task that is already done continues inline, still on the context. mutate.net's `async.configure-await-release`
mutant settles that race. With a context captured, the task's outcome is passed on through the context, after the
code holding it has suspended at the await, and the code after the await then runs on the thread pool, never inline
on the context, with the task's result or exception. A test that checks the code resumes on its context (a UI
thread, a single-threaded test context, an exclusive scheduler) kills it on every run. Without a context there is
nothing to leave and the mutant awaits as the original does: an equivalent mutant that survives on every run instead
of flaking. A caller that blocks the context's only thread on that await waits forever, as it would with the original
while the task runs (the runner's timeout catches it). No `true` ↔ `false` mutant is made for either flag.

The JavaScript/TypeScript set (`dotnet mutate list-mutators --language javascript`) covers what StrykerJS mutates.
The Babel and the Rust engine find the same mutants:

| Group | Examples |
| --- | --- |
| Operators | arithmetic, relational, equality, logical, bitwise and assignment swaps, as in C# |
| Conditions | the condition of `if`, `while`, `do`, `for` and `?:`, and any comparison or `&&`/`\|\|` → `true`, `false` |
| Unary | `++` ↔ `--`, `!x` → `x`, `-x` → `x`, `+x` → `-x`, `~x` → `x` |
| Literals | `true` ↔ `false`, `"text"` → `""`, `""` → `"mutate.net"`, `` `text` `` → ``` `` ```, `[a]` → `[]`, `[]` → `["mutate.net"]`, `{ a: 1 }` → `{}` |
| Calls | `some` ↔ `every`, `startsWith` ↔ `endsWith`, `min` ↔ `max`, ...; `xs.filter(f)`, `xs.sort()`, `s.trim()`, `xs.slice(1)` → the receiver; `a?.b` → `a.b` |
| Functions | `() => x` → `() => undefined` |
| Statements and blocks | remove a call, assignment, increment, `return;`, `throw`, `break` or `continue`; empty a function, `if`, `else`, loop or `try` body |

The Rust set (`dotnet mutate list-mutators --language rust`) covers what cargo-mutants mutates, plus the boundary
swaps Stryker makes:

| Group | Examples |
| --- | --- |
| Function bodies | replaced by a value of the return type: `0`, `1`, `-1`, `true`, `false`, `String::new()`, `"xyzzy".into()`, `None`, `Some(..)`, `vec![]`, `Ok(..)`, `Default::default()`, `()` |
| Operators | `+` → `-`, `*`; `-` → `+`, `/`; `*` → `+`, `/`; `/` → `%`, `*`; `%` → `/`, `+`; `<` → `<=`, `>`, `==`; `>` → `>=`, `<`, `==`; `<=` → `<`, `>`; `>=` → `>`, `<`; `==` ↔ `!=`; `&&` ↔ `\|\|`; bitwise and shifts; the same for `+=` and the other compound assignments |
| Unary | `!x` → `x`, `-x` → `x` |
| Boolean | `true` ↔ `false` |
| Match | remove an arm when a `_` arm follows; a guard → `true`, `false` |

Tests, `#[cfg(test)]` code, `const` items and `const fn`, macro bodies and `#[mutants::skip]` items are left alone.
A mutant that does not compile (a `-` on a `String`, a `Default::default()` for a type without `Default`) is found
from the compiler's error spans, left out as a compile error, and the build runs again.

The Go set (`dotnet mutate list-mutators --language go`) covers what Gremlins mutates, checked against the types
from go/types so every mutant compiles:

| Group | Examples |
| --- | --- |
| Arithmetic | `+` ↔ `-` (not on strings), `*` ↔ `/`, `%` → `*` |
| Relational and equality | `<` → `<=` and `>=`, `>` → `>=` and `<=`, `==` ↔ `!=` |
| Logical and bitwise | `&&` ↔ `\|\|`, `&` ↔ `\|`, `^` → `&`, `&^` → `&`, `<<` ↔ `>>` |
| Unary | `-x` → `x` (also `-1` outside constant expressions), `!x` → `x` |
| Statements | `x++` ↔ `x--`, `+=` ↔ `-=` and the other compound assignments, `x += y` → `x = y`, `break` → `continue` in a loop |

The Python set (`dotnet mutate list-mutators --language python`) covers every mutant mutmut makes, plus the
boundary negations and `break` → `continue`:

| Group | Examples |
| --- | --- |
| Arithmetic and bitwise | `+` ↔ `-`, `*` ↔ `/`, `//` → `/`, `%` → `/`, `**` → `*`, `<<` ↔ `>>`, `&` ↔ `\|`, `^` → `&` |
| Comparison | `<` → `<=` and `>=`, `>` → `>=` and `<=`, `==` ↔ `!=`, `is` ↔ `is not`, `in` ↔ `not in` |
| Logic and unary | `and` ↔ `or`, `not x` → `x`, `~x` → `x`, `-x` ↔ `+x`, a conditional expression forced down each branch |
| Literals | numbers + 1, strings to `"XX…XX"`, lower and upper case, `True` ↔ `False`, also in `case` patterns |
| Calls | each argument to `None` and removed, `dict(a=…)` keywords renamed, `.lower()` ↔ `.upper()` and the other mirrored string methods, `deepcopy` → `copy` |
| Statements | `a = b` → `a = None`, `+=` ↔ `-=` and the other augmented assignments, `a += b` → `a = b`, `break` → `return` and `continue`, `continue` → `break`, a `case` removed, `lambda: x` → `lambda: None` |

## Repository layout

| Path | What it is |
| --- | --- |
| `src/Mutate.Core` | Language-neutral core: mutants, stable keys, outcomes, scores, the report model, `ILanguageModule`, `ITestRunner`, the scheduler |
| `src/Mutate.Runtime` | The runtime switch compiled into every mutated assembly (kept C# 7.3 / netstandard2.0 compatible) |
| `src/Mutate.CSharp` | C# language module: mutators, placement guards, schemata, rollback, project loading |
| `src/Mutate.Mtp` | Test runner for Microsoft.Testing.Platform projects: sandbox, warm server-mode hosts, control file |
| `src/Mutate.JavaScript` | JavaScript/TypeScript language module and test runner (Vitest or Jest); drives the `mutate-js` engine |
| `js/` | `mutate-js`, the Node.js engine: warm Vitest and Jest drivers, and the Babel mutators and schemata (the fallback) |
| `rust/mutate-js-core` | The JavaScript/TypeScript engine in Rust (oxc), the default; built with the .NET solution when cargo is installed and shipped as `js/native/<rid>/` |
| `src/Mutate.Rust` | Rust language module and test runner: copies the package, builds the tests with cargo and runs the test binaries |
| `rust/mutate-rust-core` | The Rust engine (syn): finds the mutants of a Cargo package and writes them into its sources; shipped as `rust/native/<rid>/` |
| `src/Mutate.Go` | Go language module and test runner: copies the module, builds each package's test binary with `go test -c` and runs them |
| `go/mutate-go-core` | The Go engine (go/types, standard library only): finds the mutants of a Go module and writes them into its sources; shipped as `go/native/<rid>/` |
| `src/Mutate.Python` | Python language module and test runner: copies the project, compiles the instrumented files and runs pytest workers with mutate.net's plugin |
| `rust/mutate-py-core` | The Python engine (tree-sitter): finds the mutants of a Python project and writes them into its sources; shipped as `python/native/<rid>/` |
| `src/Mutate.Cli` | Commands and config shared by both front ends |
| `src/Mutate.Tool` | `dotnet mutate`, a .NET tool for net10.0 and net11.0 |
| `src/Mutate.App` | `mutate`, a self-contained single-file ReadyToRun binary |
| `tests/` | xUnit v3 tests on Microsoft.Testing.Platform |
| `samples/` | A small C# library, a small TypeScript module tested with Vitest and with Jest, a small Rust crate, a small Go module and a small Python package, used for end-to-end runs |
| `docs/spikes/` | Milestone 0 spike notes |

## Building the two front ends

```powershell
dotnet pack src/Mutate.Tool -c Release -o artifacts/pkg
dotnet publish src/Mutate.App -r win-x64 -c Release -o artifacts/mutate
```

Native AOT was tried for the standalone CLI and does not work yet, because Roslyn's workspace services are
composed through MEF. See [docs/spikes/m0-native-aot.md](docs/spikes/m0-native-aot.md).

## Benchmarks

Whole runs, start to report, median of 5 runs, on an Intel Core i7-11700K (8 cores / 16 threads), 80 GB
DDR4-3200, NVMe SSD, Windows 11 Pro (build 26300). Each language runs next to its own established mutation tool.
The tools' mutator sets differ; mutate.net generates at least as many mutants as the other tool on each project.

Each cell shows wall time, CPU time of all processes, peak memory of all processes, mutants, and processes
started. Killed mutants are shown where they were measured. Memory allocations per phase are in
[docs/benchmarks.md](docs/benchmarks.md); whole-run figures count peak memory, not allocations.

**Wall time** is how long the run takes on the clock. **CPU time** is processor time added up over every core
and every process the run starts, in core-seconds: 8 s wall at 30 s CPU means about 3.75 cores were busy on
average. The Python tables also give **average cores** (CPU time / wall time), **peak cores** (the busiest
240 ms of the run) and the **average clock speed** of the busy cores, measured for the whole machine (Windows
reports clock speed per core, not per process).

### C#

| App | mutate.net (`dotnet mutate`) | Stryker.NET 5.2.0 |
| --- | ---: | ---: |
| Calculator sample | 6.5 s wall<br>14.3 s CPU<br>708 MB peak<br>29 mutants<br>15 processes | 10.3 s wall<br>21.6 s CPU<br>703 MB peak<br>26 mutants<br>42 processes |
| Mutate.Core with its tests | 11.0 s wall<br>38.0 s CPU<br>2.74 GB peak<br>549 mutants<br>10 processes | 28.5 s wall<br>70.4 s CPU<br>6.90 GB peak<br>534 mutants<br>48 processes |

Stryker.NET ran with `--test-runner mtp`. On Mutate.Core, mutate.net reused its cached compiler inputs but not
earlier results. Scores on Mutate.Core: mutate.net 49.5 %, Stryker.NET 41.3 %. The standalone `mutate.exe`, the
cached and incremental runs, and per-phase CPU and allocations are in
[docs/benchmarks.md](docs/benchmarks.md#whole-runs).

### JavaScript/TypeScript

| App | mutate.net (Babel engine) | mutate.net (Rust engine) | StrykerJS 10.2.0 |
| --- | ---: | ---: | ---: |
| TypeScript on Vitest | 8.0 s wall<br>30.1 s CPU<br>1.74 GB peak<br>46 mutants<br>55 processes | 8.0 s wall<br>29.4 s CPU<br>1.73 GB peak<br>46 mutants<br>64 processes | 8.9 s wall<br>25.2 s CPU<br>1.41 GB peak<br>45 mutants<br>34 processes |
| TypeScript on Jest | 9.5 s wall<br>44.9 s CPU<br>3.09 GB peak<br>46 mutants<br>10 processes | 9.6 s wall<br>44.7 s CPU<br>3.08 GB peak<br>46 mutants<br>19 processes | 13.9 s wall<br>87.8 s CPU<br>5.91 GB peak<br>45 mutants<br>52 processes |

StrykerJS ran with `coverageAnalysis: perTest` and no type checker, as mutate.net does not type-check either.

On these small samples the two JavaScript engines take the same time, because running the tests dominates. The
engine only matters on large code bases:

| Engine alone, Vitest's 65-file bundle (83,098 mutants) | Wall time | CPU time | Allocated | Peak memory |
| --- | ---: | ---: | ---: | ---: |
| Babel engine (Node.js) | 41.4 s | 46.6 s | 9.93 GB | 1.21 GB |
| Rust engine (oxc) | 1.34 s | 1.31 s | 1.07 GB | 249 MB |

That is about 30 times faster with a ninth of the allocations.

### Rust

| App | mutate.net (`dotnet mutate`) | cargo-mutants 27.1.0, `-j 8` | cargo-mutants 27.1.0, default (1 job) |
| --- | ---: | ---: | ---: |
| rust-calculator sample | 2.2 s wall<br>3.75 s CPU<br>226 MB peak<br>59 mutants, 43 killed<br>62 processes | 22.2 s wall<br>101.7 s CPU<br>1.45 GB peak<br>58 mutants, 43 caught<br>566 processes | 70.7 s wall<br>87.5 s CPU<br>239 MB peak<br>58 mutants<br>531 processes |
| strsim 0.11.1 | 16.4 s wall<br>99.2 s CPU<br>269 MB peak<br>369 mutants, 226 killed<br>309 processes | 270.8 s wall<br>2,201 s CPU<br>5.83 GB peak<br>363 mutants, 276 caught<br>7,582 processes | not measured: stopped after about 25 minutes with fewer than half its mutants tested |

cargo-mutants ran with `-j 8`, matching the 8 test hosts mutate.net starts. Its default is one job, shown in the
last column. mutate.net builds each test binary once with every mutant in it; cargo-mutants rebuilds the crate
for each mutant. On strsim, mutate.net left 92 mutants without coverage. Details in
[docs/benchmarks.md](docs/benchmarks.md#rust-next-to-cargo-mutants).

### Python

| App | mutate.net, `monitoring` coverage (default) | mutate.net, `switch` coverage | mutmut 3.10.0, under WSL 2 |
| --- | ---: | ---: | ---: |
| python-calculator sample (median of 5) | 2.13 s wall<br>6.8 s CPU<br>3.2 cores avg, 7.6 peak<br>4.61 GHz<br>65 mutants, 44 killed | 1.94 s wall<br>7.1 s CPU<br>3.6 cores avg, 9.0 peak<br>4.60 GHz<br>65 mutants, 44 killed | 1.43 s wall<br>3.8 s CPU<br>2.6 cores avg, 3.5 peak<br>4.63 GHz<br>60 mutants, 40 killed |
| more-itertools 11.2.1 (one run) | 24.1 min wall<br>9,599 s CPU<br>6.6 cores avg, 12.4 peak<br>4.54 GHz<br>4,766 mutants, 3,426 killed, 348 timeouts | 34.0 min wall<br>15,301 s CPU<br>7.5 cores avg, 13.5 peak<br>4.55 GHz<br>4,766 mutants, 3,428 killed, 347 timeouts | 19.7 min wall<br>6,225 s CPU<br>5.3 cores avg, 13.8 peak<br>4.58 GHz<br>4,439 mutants, 3,832 killed, 95 timeouts |

**mutmut is faster on both projects.** more-itertools (about 7,300 lines in two modules, 765 tests with 21,194
subtests) shows where mutate.net's time goes: every mutant sits behind a `__mutate__(id)` switch inside the
expression it changes, so hot loops evaluate many switches and the instrumented tests run 2.4x slower than plain
ones; mutmut switches once per function call. That cost is the next thing to redesign.

- **Coverage mode.** `--python-coverage monitoring` (the default; `"pythonCoverage"` in mutate.json) runs a plain
  copy under Python 3.12's `sys.monitoring` and counts a mutant reached when its statement ran; the coverage step
  took 38 s on more-itertools, timing included, against 87 s for `switch`, which records each switch a test
  evaluates. Both give a 79.2 % score there. On the small sample `monitoring` costs about 0.2 s more (the plain copy
  and timing every test once).
- **mutmut ran under WSL 2**, because it needs `fork`; Windows Python runs the same more-itertools suite 37 % slower
  than WSL's (12.9 s against 9.4 s), so its timings cross an OS boundary. All figures are machine-wide, so WSL's
  virtual machine is counted.
- **mutmut hung** on one `_concurrent_tee` mutant in 2 of 3 runs on more-itertools (its timeout did not stop it).
  The run in the table had a watchdog that killed any mutant process older than 2 minutes; it killed that one.
- The more-itertools rows are one run each: a run takes 20 to 34 minutes.

Details in [docs/benchmarks.md](docs/benchmarks.md#python-next-to-mutmut).

### Go

| App | mutate.net (`dotnet mutate`) | Gremlins 0.9.2 |
| --- | ---: | ---: |
| go-calculator sample | 3.1 s wall<br>4.48 s CPU<br>303 MB peak<br>21 mutants, 16 killed<br>49 processes | 7.8 s wall<br>26.2 s CPU<br>1.54 GB peak<br>20 mutants, 15 killed<br>135 processes |
| go-udiff 0.4.2 | 88.2 s wall<br>514.8 s CPU<br>22.10 GB peak<br>870 mutants, 609 killed<br>2,148 processes | 812.2 s wall (one run)<br>3,628 s CPU<br>54.02 GB peak<br>861 mutants, 601 killed<br>5,671 processes |

Gremlins ran as `gremlins unleash` with its defaults. On go-udiff both tools start many `go test` processes at
once, so peak memory is high for both, and mutants that make the tests loop take each tool until its timeout. A Gremlins run on go-udiff took 13 minutes or more, so its column is one run, not a median of 5. Details
in [docs/benchmarks.md](docs/benchmarks.md#go-next-to-gremlins).

The test machine in full, how each number was measured, build times and how to reproduce:
[docs/benchmarks.md](docs/benchmarks.md).

## Roadmap

- **M2: run the tests.** Warm MTP test hosts in server mode, a per-test coverage pass, run only
  covering tests, stop at the first kill, timeouts. See [docs/milestones/m2.md](docs/milestones/m2.md).
- **M3: incremental runs.** Result cache keyed by mutant and test fingerprints, `--since <git-ref>`,
  HTML and Markdown reports. See [docs/milestones/m3.md](docs/milestones/m3.md).
- **M4: JavaScript/TypeScript.** A second language module and a Vitest runner on the same core.
  See [docs/milestones/m4.md](docs/milestones/m4.md).
- **M5: Jest.** The same engine drives Jest through in-band `runCLI` calls.
  See [docs/milestones/m5.md](docs/milestones/m5.md).
- **M6: the JavaScript engine in Rust.** `rust/mutate-js-core` finds and places the same mutants as the Babel
  engine with oxc, about 30x faster. It ships with the tool and is the default; Babel takes over where it is not
  built or fails (`--js-engine babel` picks Babel). See [docs/milestones/m6.md](docs/milestones/m6.md).
- **M7: Rust.** A Rust language module: mutate-rust-core (syn) places every mutant behind a runtime switch, cargo
  builds the tests once, and each mutant runs only the tests that reach it. See [docs/milestones/m7.md](docs/milestones/m7.md).
- **M8: Go.** A Go language module: mutate-go-core (go/types) places every mutant in a typed closure, each
  package's test binary is built once, and each mutant runs only the tests that reach it. See [docs/milestones/m8.md](docs/milestones/m8.md).
- **M9: Python.** A Python language module: mutate-py-core (tree-sitter) places every mutant behind
  `__mutate__(id)`, pytest workers collect the tests once and run mutant after mutant, and code that runs on
  import gets a fresh process. See [docs/milestones/m9.md](docs/milestones/m9.md).
- **Next:** benchmarks for Rust, Go and Python next to those languages' own mutation tools.

## License

[MIT](LICENSE)
