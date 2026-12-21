# Performance notes

Measured on `samples/Calculator` (1 source file, 14 mutants), Windows x64, .NET 11, 2026-12-19.
Milestone 1 does not run tests yet: these numbers cover load, generate, place and emit.

## Where the time went (before)

| Phase | Time |
| --- | --- |
| Load (MSBuild design-time build through MSBuildWorkspace) | 1,900 ms |
| Generate | 120 ms |
| Check (bind every mutated file before emitting) | 40 ms |
| Emit | 100 ms |
| **Total** | **~2,200 ms** |

85% of a run was the MSBuild design-time build, which only exists to discover the compiler inputs.

## What changed

1. **Compiler-inputs cache** (`src/Mutate.CSharp/Loading/InputsCache.cs`). After a full MSBuild load the
   inputs (source paths, references, parse and compilation options, analyzer configs, and the source
   generators that actually produced code) are saved to `obj/mutate/<project>.inputs.json`. Later runs
   rebuild the compilation directly: parallel parse, file references, only the generators that matter.
   The cache is used only while its fingerprint matches: the project file, every `Directory.Build.*`,
   `Directory.Packages.props`, `global.json` and `NuGet.config` above it, the restore output, the MSBuild
   properties, the tool build and the set of `.cs` files. If a cached build fails, the run falls back to a
   full MSBuild load once before reporting an error. `--no-cache` forces the full load.
2. **Optimistic emit.** The separate "check" pass bound every mutated file before emitting, then emit bound
   them again. Placement guards make compile errors rare, so the engine now emits once and only rolls back
   (from the emit diagnostics) when it has to.
3. **Start-up.** Tiered PGO is off in both front ends (a run is a short-lived process; about 4% faster).

## After

Standalone `mutate.exe` (self-contained, single-file, ReadyToRun):

| Phase | First run | Repeat runs |
| --- | --- | --- |
| Load | 1,830 ms (MSBuild) | 65 ms (cache) |
| Bind references | 9 ms | 39 ms |
| Generate | 108 ms | 121 ms |
| Emit | 110 ms | 112 ms |
| **Total (in process)** | **2,080 ms** | **~370 ms** |
| **Wall clock** | ~2,200 ms | **~450 ms** |

Repeat runs are about 5x faster. The `dotnet mutate` tool runs the same code under the JIT, so a repeat run
takes about 1.5 s: most of that is JIT-compiling Roslyn.

## What is left, and the next levers

- **Roslyn warm-up** (~230 ms of generate + emit on a tiny project) is mostly one-time binder set-up and
  does not grow with project size; on large projects generate and emit run file-parallel.
- **The `dotnet mutate` tool** would get the standalone binary's speed from RID-specific, ReadyToRun tool
  packages (`ToolPackageRuntimeIdentifiers`). That needs the RID packages split from the multi-targeted
  framework-dependent package; it is a packaging change, not a code change.
- **A warm compile server** (like the C# compiler's VBCSCompiler) that keeps Roslyn loaded between runs would
  remove the remaining start-up and warm-up cost in watch-mode or IDE use.
- **First run** stays bound by the MSBuild design-time build. It happens once per change to the project's
  build inputs.

## Milestone 2: running the tests

Same sample, 5 xUnit v3 tests, 8 hosts, 2026-12-19:

| Phase | Time |
| --- | --- |
| Coverage pass (start one host, discover, run each test alone) | 1,750 ms |
| Mutants (8 covered mutants, hosts started on demand) | 810 ms |

Almost all of this is host start-up (an MTP test app takes about 1 s to start and connect). Once a host is
warm, a mutant costs one run request of a few milliseconds. Next steps, in order of expected gain:

- Start fewer hosts when there are few mutants: with 8 mutants, 8 hosts spend more time starting than testing.
- Overlap host start-up with the project load and emit.
- Attribute coverage from one batched run instead of one request per test, once suites of a few thousand
  tests are measured.

## Large test suites

A user's run against 10,700 xUnit v3 tests gave no result in 25 minutes. Reproduced with a generated suite
(`python3 bench/generate_large_suite.py <dir>`: 300 classes, 10,500 mutants, 10,200 tests), 2 hosts, 4 shared cores,
2026-12-21.

What was slow: xUnit v3 finds every test again for each run request (reflection over the whole assembly, then a
uid filter), so a request costs time in proportion to the size of the suite, about 45 µs per test in it: 60 ms per
request with 1,020 tests, 450 ms with 10,200, however few tests the request runs. The coverage pass made one request
per test on one host, so it grew with the square of the suite: 10,200 × 0.45 s is about 76 minutes before the first
mutant ran, with no output but "still testing ...".

What changed:

- The coverage pass runs the tests in batches, one request per batch, on every host at once. Batch size is
  ⌈suite size / 256⌉, at most 100, so the pass makes about 256 requests whatever the suite's size; up to 256 tests a
  test still has a batch of its own. Tests are sorted by fully qualified name first, so a batch holds the tests of
  the same classes. Each test is attributed what its batch reached (a mutant may run a few neighbouring tests more
  than it needs, which costs far less than a request); the batch's hit counts go to its first test, so the totals
  the hit limit is derived from are exact.
- `--test-filter` selects tests by name or trait; only those run, in the coverage pass and for each mutant.
- The fixed cost of a request (the median of each batch's time less its tests' own time) is added to each mutant's
  time limit, so suites where a request takes seconds do not time out mutants.
- Progress: the coverage pass prints tests done / total, the mutants done / total with the time left, every 10% or
  15 seconds.
- A wrong verdict that long runs made visible: a run stopped at its first failure is only cancelled, and the host
  went on reporting on it while the next mutant's run went. A late failure could then kill the next mutant (a
  `Calc29` mutant "killed by" a `Calc8Tests` test) or stop its run with no result (`RuntimeError`): 6 of 9,628
  mutants in the 10,200-test run. A host now keeps only updates of the current run (by the run id MTP puts on each
  update) for the tests it asked for.

| Suite | Phase | Before | After |
| --- | --- | --- | --- |
| 10,200 tests, 10,500 mutants | coverage | ~76 min (10,200 × 0.45 s, measured per request) | 61 s |
| | mutants (9,628 run) | not reached | 37.7 min (0.47 s a mutant a host; run before the stale-update fix) |
| 1,020 tests, 1,050 mutants | coverage | 58.2 s | 7.9 s |
| | mutants | 29.9 s | 23.4 s |
| | total | 94 s | 37 s |
| 10,200 tests, `--test-filter "Big.Tests.Calc1?Tests.*" --mutate "Calc1?.cs"` (340 tests, 350 mutants) | coverage | ~76 min (no filter: every test) | 6.2 s |
| | total | | 86 s |
| mutate.net's Mutate.Core with its 93 tests, 1,278 mutants | coverage | 5.3 s | 3.6 s |
| | total | 45.0 s | 38.5 s |

Verdicts match: on the 1,020-test suite every mutant has the same status before and after (twice over); on
Mutate.Core the counts are the same give or take one mutant.

What is left: each mutant is one run request, and with xUnit that request pays for finding the whole suite again
(0.45 s at 10,200 tests), so the mutants of a 10,000-test suite take about half a second each per host. A filter
does not lower that cost per request (the framework still finds every test); `--mutate`, `--since` and the result
cache lower the number of mutants. Testing several mutants in one request would need the host to switch the active
mutant per test, which needs a hook into each framework.
