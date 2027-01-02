# Performance notes

Measured on `tests/fixtures/Calculator` (1 source file, 14 mutants), Windows x64, .NET 11, 2026-12-19.
These numbers are from milestone 1, which did not run tests yet, so they cover load, generate, place and emit.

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
   properties, the tool build and the set of `.cs`, `.razor` and `.cshtml` files. If a cached build fails, the run falls back to a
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
  framework-dependent package; it is a packaging change, not a code change. The
  [standalone packages](installation.md) have it already: 4.8 s against 6.2 s on the Calculator sample
  ([benchmarks](benchmarks.md#standalone-packages-next-to-the-net-tool)).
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
  tests are measured. Done in preview5: see [Large test suites](#large-test-suites).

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

- The coverage pass runs the tests in batches, one request per batch, on every host at once (since preview9 only above 5,000 tests where a request is cheap, see
  [large real projects](#large-real-projects)). Batch size is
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
| | total | | 84 s |
| mutate.net's Mutate.Core with its 93 tests, 1,278 mutants | coverage | 5.3 s | 3.6 s |
| | total | 45.0 s | 38.5 s |

Verdicts match: on the 1,020-test suite every mutant has the same status before and after (twice over); on
Mutate.Core the counts are the same give or take one mutant.

These figures are from preview5. Since preview8 an xUnit v3 host on Microsoft.Testing.Platform looks only through the test classes it needs
([more](#what-mutato-shows)), so a request should cost less; this suite was not measured again.

What was left then: each mutant is one run request, and with xUnit that request pays for finding the whole suite again
(0.45 s at 10,200 tests), so the mutants of a 10,000-test suite take about half a second each per host. A filter
does not lower that cost per request (the framework still finds every test); `--mutate`, `--since` and the result
cache lower the number of mutants. Testing several mutants in one request would need the host to switch the active
mutant per test, which needs a hook into each framework.

## F# projects

Since preview7 the F# module type-checks the project while it parses it. That is what lets it swap `List.head` for
`List.last` and leave `+` on strings alone, and it is not free: FSharp.Compiler.Service needs about 2 s for its first
check, mostly to compile itself (JIT), and little more on a larger project. What it saves is a compile:
a change that does not type-check used to fail the first `fsc` run, and every round of failures costs a whole
compile. On the sample repeated 25 times, analyze went from 0.6 to 3.8 s and compiling from 6.1 to 4.7 s, while the
number of mutants grew by 27%; the time per mutant is the same (21 ms). The numbers are in
[benchmarks.md](benchmarks.md#f-preview6-against-preview7).

- **One parse to check the layout.** After placing its mutants, each file is parsed once, in parallel, so a switch that
  breaks F#'s indentation rules is dropped in milliseconds and not by a failed compile. Only a file that does not
  parse is searched, by halving.
- **What is left:** the type checker starts cold in every run. Shipping FSharp.Compiler.Service precompiled
  (ReadyToRun) with the tool should cut most of those 2 s; that is not measured.

## Enterprise solutions

A user measured mutate.net at only 1.0 to 1.5 times Stryker.NET's speed on a banking solution (several projects, 322
tests), against about 2 times on Mutate.Core. Reproduced with a generated solution of the same shape,
`bench/enterprise/Bank`, which has since been replaced by the [Bank sample](../samples/README.md): Domain, Application and Infrastructure class
libraries with project references, dependency injection, in-memory repositories with simulated latency, records,
LINQ, async; 147 files, 8,200 lines. Its `Bank.Application.Tests` holds 368 xUnit v3 tests on Microsoft.Testing.Platform:
unit tests of validators and calculators (well under a millisecond each), service tests on a shared seeded fixture,
theories, and end-to-end tests of month-end and reporting that take 50 to 400 ms each and cover most of the code.

The Bank sample runs the same way:

```sh
cd samples/Bank/csharp
dotnet mutate --project src/Bank.Application -t tests/Bank.Application.UnitTests \
  -t tests/Bank.Application.IntegrationTests --timings
```

### Where the time went (before)

On 4 cores with the defaults (2 hosts), 3,236 mutants tested: load, generate and emit took 6 s, the coverage pass
8 s, the mutants 590 s, 97% of the run. In the mutant phase:

- **Kills paid for the integration tests.** A mutant's covering tests were sorted fastest first, but they went to
  the host in one run request, and xUnit runs a request's tests in its own order, test collections in parallel.
  Stopping at the first failure only cancels the request; the slow end-to-end tests that had started meanwhile ran
  on. 1,967 kills came from a test of a few milliseconds, yet a killed mutant cost about 200 ms of host time.
- **Survivors run every covering test**, and the end-to-end tests cover most of the code: a survivor cost about
  0.9 s. Stryker.NET pays this too; it is the floor of any tool that runs the tests.
- **The hosts were mostly idle.** The tests wait on (simulated) I/O: 4 hosts kept 72% of the 4 cores busy in the
  coverage pass, so the default of 2 left more than half the machine idle. Half the cores is a good default for CPU-bound unit tests, not for service and integration tests.
- **More mutants than Stryker.NET** (3,236 tested against 2,411 at `--mutation-level Complete`): mutate.net has more
  mutators and does not skip blocks Stryker.NET considers already covered. This is work, not waste.
- **A wrong verdict**: a host handling an update of about a hundred test results kept going through it after its
  run had ended, outside the lock, and wrote the rest into the next run's results, calling the next run's callback.
  The next mutant was then "killed" at once (0 to 3 ms) by a test of the run before. 7 of 3,236 mutants on Bank.

Small samples hide all of this: their tests are uniform and fast, so a request is short whatever its order, and
unit tests keep the cores busy.

### What changed

- **Test stages** (`--test-stages`, `"testStages"`, default 3). The covering tests, fastest first, are split into up
  to three run requests: the first holds the fast tests up to the request's fixed cost (at least 20 ms of baseline
  time), each later one up to 4 times the time before it, and a last stage shorter than a request's fixed cost joins
  the one before. The next request is sent only when the one before killed nothing, so a mutant a unit test kills
  no longer waits for the end-to-end tests. A survivor pays at most two extra requests (about 40 ms each on Bank).
  Each stage gets its own time limit from its tests' baseline. Mutants in static initializers, which need a fresh
  host, ran in one request up to preview7; see [the tests that matter first](#the-tests-that-matter-first).
  `--test-stages 1` restores one request per mutant.
- **More hosts for C# and F#.** The default is one host per logical core (at most 16). The coverage pass measures how busy
  the hosts kept the machine (their processes' CPU time over the pass's wall time); when they left cores idle, the
  mutant phase runs more hosts, cores × busy-share inverted, up to twice the cores (three times since preview8, at most 24). The run prints
  the decision ("the hosts kept 72% of the cores busy in the coverage pass: running 6 at once instead of 4"). An
  explicit `--concurrency` or `"concurrency"` is kept as given. The other languages, and since preview8 C# and F# too, add processes
  [while the mutants run](#what-the-bank-and-the-calculator-show).
- **The stale-update fix.** Each run owns its results and callback; an update reads its run once, under the lock,
  and an update for a finished run is dropped.
- **`--timings`** (`"timings": true`) prints where the time went, and the JSON report's `phases` always carry the
  same figures (`run:` entries, with counts).

### Reading `--timings`

```text
Phase timings (wall clock):
  build tests                   700 ms
  load (msbuild)               3768 ms
  generate                     3512 ms
  emit                         2699 ms
  coverage pass                6984 ms   368 tests, 184 requests, 40 ms fixed cost per request
  mutants                    209232 ms   3236 tested on 5 host(s) (the coverage pass kept 73% of 4 cores busy), 323 ms per mutant per host
  reports                       133 ms
  total                      229591 ms
Test hosts (summed over hosts running at once):
  sandbox copy                12 ms   61 files linked (6.5 MB), 4 copied (0.6 MB)
  host start                2409 ms        5 x   mean   482 ms   max   814 ms
  discovery                  527 ms
  coverage request         21407 ms      184 x   mean   116 ms   max  1805 ms   hosts used 73% of the machine's 4 cores
  host start (fresh)        9803 ms       16 x   mean   613 ms   max   960 ms
  mutant run             1045875 ms     5000 x   mean   209 ms   max  3678 ms
  mutant killed           242160 ms     2423 x   mean   100 ms   max  2653 ms
  mutant survived         790998 ms      793 x   mean   997 ms   max  3102 ms
  staged mutant           981566 ms     2660 x   mean   369 ms   max  3102 ms
  stages skipped         3310393 ms     3074 x   mean  1077 ms   max  6425 ms
  hint: survivors took 76% of the mutant time (997 ms each): ...
```

- The first block is wall clock, in order. `build tests` is the `dotnet build` of the test projects (1 to 2 s when
  they are up to date). The load phases are the same as in the JSON report. `coverage pass` gives the fixed cost of
  one run request (what a request costs beyond its tests' own time); `mutants` gives the hosts used and the cost of
  a mutant on one host.
- The second block is summed over the hosts, so it can exceed the wall clock. `mutant run` counts run requests
  (with stages, more than mutants). `mutant killed`, `survived` and `timeout` are what each verdict cost, all stages
  together. `stages skipped` is the baseline time of the stages a kill made unnecessary: the time the stages saved,
  roughly. `host start (fresh)` is the hosts started for mutants in static initializers. All stages of such a mutant run in one host, so
  `mutant run` counts them as one.
- Hints name the biggest cost: survivors (slow tests that cover much of the code), timeouts, fresh hosts, the build.

### What the reports cost

Reports are written once, at the end, so they hardly count. On a report of 2,623 mutants the first `toon` file takes
about 0.1 s and the first `pdf` a little less, two to three times as long as `json`, in a run of over a minute.
`--timings` shows them on the `reports` line, and nothing is spent on a reporter that is not asked for. The figures for
every format are in [benchmarks.md](benchmarks.md#report-formats).

### Code coverage in the reports

C# and F# runs measure [line, branch and method coverage](code-coverage.md) with one more run of the tests over the original code. It runs next to
the loading and compiling of the mutants, all tests in one request, in one process. On the unit tests of the Calculator and of Bank.Application the run
times with and without it lay within each other's spread, for 5 to 7% more CPU time
([numbers](benchmarks.md#code-coverage-in-the-reports)). `--timings` shows it as `code coverage`. A suite whose tests wait a lot can take longer than
the mutants, since this run goes through them one process at a time; the run then says `measuring code coverage` while it waits.
`--no-code-coverage` leaves it out.

The other languages measure it with their own tools, also in one more run of the tests over the original code, next to the build of the mutants where the
build tool allows it. On the Calculator that added 0.1 s or less in Go, Rust, Python and TypeScript, 0.1 s in C, 0.5 s in Java and 0.6 s in PHP. In PHP with Xdebug the measuring itself
takes 0.7 s for the Calculator (8.8 s in preview8) and about 11 s for the Bank (about 60 s), see [below](#the-coverage-fixes-of-preview-9). In C++ it
added 7 s to a first run of 18 s, since the code is compiled a second time with coverage switched on. Later runs with the same output folder compile only what changed,
and took as long with it as without. In PHP the mutants wait until the coverage is measured, because both at once would take the most memory of the whole run.

#### The coverage fixes of Preview 9

Preview 9 shows [two gaps that Preview 8 hid](code-coverage.md#two-gaps-that-other-tools-hide). Only PHP with Xdebug got slower by that, and it is now faster than
before. The time of the measuring alone, as the median of the runs (Linux, 4 cores, Dec 29):

| Language | Sample | Preview 8 | With the fixes | Runs each |
| --- | --- | ---: | ---: | ---: |
| PHP (Xdebug) | Calculator | 8.8 s | 0.7 s (12.7 s at first) | 3 to 5 |
| PHP (Xdebug) | Bank | 57 s and 68 s | 11 s and 12 s (95 s at first) | 2 (at first: 1) |
| C# | Calculator | 1.16 s | 1.23 s | 16 |
| C# | Bank.Application | 1.49 s | 1.49 s | 8 |
| F# | Calculator | 1.11 s | 1.15 s | 16 |
| F# | Bank.Application | 1.55 s | 1.53 s | 8 |
| TypeScript | Calculator | 1.8 s | 1.7 s | 2 to 3 |
| Python | Calculator | 0.67 s | 0.71 s | 6 |
| Python | Bank | 4.3 s | 4.2 s | 3 |
| Go | Calculator | 0.60 s | 0.60 s | 6 |
| Go | Bank | 6.3 s | 6.6 s | 3 |
| Rust | Calculator | 1.1 s | 1.1 s | 4 |
| Rust | Bank | 10.6 s | 10.0 s | 3 |
| C | Calculator | 1.3 s | 1.3 s | 6 |
| C | Bank | 4.5 s | 4.5 s | 3 |
| C++ | Calculator | 37.5 s | 37.1 s | 3 |
| Java | Calculator | 11.9 s | 11.9 s | 4 |

Besides PHP, every difference is smaller than the spread between runs of the same version. C++ and Java include compiling the code and starting the build
tool, next to the rest of the run.

PHP lost its time in two places. Xdebug decides for each file, when PHP loads it, whether to follow it, and PHPUnit names the project's files only after most of
PHPUnit itself is loaded, so Xdebug followed PHPUnit too. mutate.net now names them before anything is loaded. And PHPUnit goes through every path of every function
after every test, only to keep less than Xdebug told. mutate.net now gives PHPUnit the lines and adds up the branches itself. With PHPUnit 9 only the first of the
two applies.

### Tuning

- **Survivors dominate**: narrow the run (`--mutate`, `--since`, `--test-filter "Category!=EndToEnd"` when the slow
  tests are worth less per second), or let more hosts run when the tests wait on I/O (`--concurrency`).
- **Hosts at 100% CPU**: tests are CPU bound; more hosts than cores will not help. Lower `--concurrency` if the
  machine is shared.
- **Shared CI runners** where the coverage pass is not representative: set `--concurrency`; automatic concurrency
  then stays off.
- **Many timeouts** (endless loops are not among them, they stop at the hit limit): lower `--timeout-ms` when the tests are fast (the default adds 5 s to each limit).
- **`--test-stages`**: 3 suits suites that mix unit and integration tests. 1 suits suites of uniform tests where
  every request costs the same, or frameworks with a high fixed cost per request (shown as the coverage pass's
  "fixed cost per request").

### After

4 logical cores (a shared Linux VM, so the numbers are noisy), .NET 11, `dotnet mutate` Release build, a run with
`--no-result-cache`, wall clock from start to report, the median of 3 runs unless one is given. "Before" is
origin/main (1.0.0-preview5) with its defaults (2 hosts); "after" is this branch with its defaults (4 hosts,
raised automatically). Stryker.NET 5.2.0 ran with `--test-runner mtp --skip-version-check -r json
--mutation-level Complete` from the test project's folder.

| Project | Before | After | Stryker.NET 5.2 | After vs before | After vs Stryker.NET |
| --- | ---: | ---: | ---: | ---: | ---: |
| Bank (368 tests, 3,236 mutants tested; Stryker.NET 2,411) | 605.8 s | 196.9 s (6 hosts) | 995.5 s (2 runs: 995.5 / 1,010 s) | 3.1x | 5.1x |
| Bank, after, `--concurrency 2` (stages only) | | 545.0 s (1 run) | | 1.11x | |
| Bank, after, `--concurrency 2 --test-stages 1` | | 609.9 s (1 run) | | 0.99x | |
| Mutate.Core (149 tests, 1,793 mutants tested; Stryker.NET 1,281) | 74.9 s | 41.0 s (7 hosts) | 194.1 s | 1.8x | 4.7x |
| Calculator sample (7 tests, 30 mutants tested; Stryker.NET 18) | 7.4 s | 7.3 s | 15.4 s | 1.0x | 2.1x |

Before, mutate.net was 1.6 times Stryker.NET's speed on Bank, the user's 1.0 to 1.5 times; on Mutate.Core 2.6
times. Bank's runs: before 591.1 / 605.8 / 634.7 s, after 173.1 / 196.9 / 206.9 s. On Bank's mutant phase at 2 hosts,
stages cut the host time of killed mutants from 483 s to 251 s, but added about 100 s to the survivors (three
requests instead of one, and xUnit can no longer overlap a stage's slow tests with the fast ones), so stages alone
save about 11%. Most of the gain is the host count: at 4 hosts and up, the cores the waiting hosts leave idle get used.

Verdicts: every mutant has the same status in the three "after" runs of Bank but for 4 loop mutants (a hit-limit
timeout one run, killed by the overflow the loop causes in another). Against "before", 7 to 11 mutants per run go
from Killed to Survived: each was "killed" in 0.1 to 9 ms, by a test of the previous run (the stale-update race);
which mutants it hits changes from run to run (the three "before" runs differ from each other in 16 to 19 verdicts,
the "after" runs in at most 4). A further 4 to 8 loop mutants go from Timeout to Killed and one RuntimeError (a stale
update that ended a run) is Killed. On Mutate.Core and the Calculator the verdicts match but for 1 or 2
timing-dependent mutants per run, the same spread as between two "before" runs.

### What is left

- Survivors run every covering test; on Bank they are three quarters of the mutant time and set the floor. Only
  fewer survivors (better tests), fewer mutants, or a narrower `--test-filter` lower it.
- Since preview8, C# and F# runs also add hosts while mutants run and cores are idle ([how](#what-mutato-shows)), as the other languages do since preview7.
- Mutants in static initializers need a fresh host. Since preview8 their tests run
  [in stages too](#the-tests-that-matter-first).
- A test's baseline time does not include its class or collection fixture, so a stage of "fast" tests can still pay
  for a slow fixture the first time it is used in a host.
- The Bank solution's latency is simulated (`Task.Delay`); real I/O also uses CPU, so the gain from more hosts on a
  real solution is likely smaller than here.

## 1.0.0-preview7 as a whole

Mutate.Core in these tables is one project of mutate.net, its core library. The run over the whole solution is
[further down](#mutatenet-on-its-own-code).

preview7 adds features, not speed. With all of them merged, whole runs next to preview6 on one 4 vCPU Linux container
(2026-12-22, medians; the method and every row are in [benchmarks.md](benchmarks.md#100-preview7-every-feature-together)):

| Project | preview6 | preview7 | What changed |
| --- | ---: | ---: | --- |
| Bank.Application | 174.1 s | 183.4 s | Same mutants |
| Mutate.Core | 84.0 s | 73.1 s | Same mutants |
| Calculator | 5.6 s | 5.4 s | Same mutants |
| Blazor sample | 6.8 s | 6.4 s | 138 mutants tested, 40 before: `.razor` files are new |
| F# sample | 7.6 s | 7.4 s | 77 mutants tested, 57 before: more mutators |

The differences on the same mutants are within what runs vary by on this machine: Bank.Application took 182 to 215 s with
preview7 and 172 to 191 s with preview6 (3 runs each).

What makes a preview7 run take longer than a preview6 one is work it did not do before:

- **`arch.*` mutants** need a test process each, about 0.3 s ([Architecture tests](#architecture-tests)).
- **`property.*` mutants** apply to projects where FsCheck or CsCheck code is found, and a longer time limit (30 s then, 10 s since preview9) to those of them whose
  tests use threads or measure time. When this was measured, a test file that only mentioned such code in a string turned them on too: Mutate.Core's own tests did that, and
  the run took 143 s instead of 73 s. Strings and comments no longer count. `--exclude-mutator property.*` turns the mutants off
  ([property-testing.md](property-testing.md)).

## What the Bank and the Calculator show

The [two samples](benchmarks.md#the-two-samples-in-every-language) are the first projects measured in every language, and they show
where time is still lost:

- **Too few processes outside .NET (fixed).** C# and F# runs start more test hosts when the coverage pass leaves cores idle. The
  other languages stayed at half the cores, 2 on the 4 vCPU machine, even when the tests only waited. Their coverage pass runs in
  one process and says nothing about it, so they now look at the machine's cores every second while mutants run. When less than
  85% of them were busy, the run adds as many processes as would fill them, at most twice as many as before, up to twice the
  cores (at most 24), or one per core for JavaScript/TypeScript, whose processes take a core and up to a gigabyte each. Nothing is
  added when memory is over 70% full or when `--concurrency` is given. The run prints it: "23% of the cores were busy: running 4 at
  once from here on". The Bank takes 69 s instead of 261 s in Rust, 57 s instead of 209 s in Go, 256 s instead of 928 s in Python
  and 215 s instead of 387 s for the React module (2026-12-23).
- **Vitest was behind StrykerJS (fixed):** 207 s against 162 s on the React module, 56 s against 39 s on the Calculator (2026-12-27). See
  [what preview 9 changed](#speed-and-memory-in-preview-9).
- **C++ waits for the compiler.** With preview8 the Calculator took 30.4 s, of which 17 s was compiling, with the build for code coverage next to it; Mull needed
  16.7 s in all. The Bank compiled twice, 72 s and 95 s of its 4 min 53 s, because the mutants that do not compile are only known after the first
  build. C compiles in about a second.
- **Choosing tests pays when they are slow.** The Bank in C takes 56.5 s; Mull, which runs the whole test program for each mutant, takes 13 min 33 s. On the
  Calculator, whose tests take milliseconds, Mull is faster.
- **The fixes from [self-mutation](self-mutation.md) cost no time:** the code before and after them took the same time on one
  machine, 25 to 28 s and 27 to 28 s on the C# Calculator with its unit tests, 6.5 s on the Rust and 10 s on the Python Calculator.
- **Time limits:** 67 mutants of the TypeScript Calculator never end. In 14 of them the changed code is outside the loop, so the
  hit limit does not see them and each waits 5 s. Preview 9 finds these loops too.

## What Mutato shows

[Mutato](https://mutato.dev/) 0.9.10 was faster than preview7 on five of six C# and F# runs. preview8 was faster than it on five of
them, and preview9 takes about as long as Mutato 0.9.15 ([numbers](benchmarks.md#next-to-mutato)). On mutate.net's own code Mutato was still faster on every project, before the change of
[the next section](#the-tests-that-matter-first) ([numbers](comparison.md#three-tools-on-mutatenets-own-code)). `Bank.Application` with unit tests, one run each, shows
where the time went and what changed:

| Phase | preview7 | Mutato 0.9.10 | preview8, repeat run |
| --- | ---: | ---: | ---: |
| Load, generate and build | 7.3 s | 12.3 s | 7.2 s |
| Coverage pass | 8.8 s (252 requests, 38 ms fixed cost each) | 0.5 s | 2.4 s (254 requests, no fixed cost) |
| Mutants | 14.3 s (48 ms per mutant in each of 5 hosts) | 2.3 s (about 4 ms per mutant in each of 3 processes) | 4.1 s (16 ms per mutant in each of 6 hosts) |

The preview8 column is from another container of the same size. What changed for C# and F#:

- **The 38 ms per request were a delayed acknowledgement.** A request that cancels the rest of a run was not covered by
  [the fix for the others](#delayed-acknowledgements-on-linux).
- **Only the test classes that are needed.** An xUnit v3 host looks through every class for the tests it was asked to run. It is now told which classes hold them.
- **Mutants in static fields run fewer tests.** The coverage pass records which tests read a static field, so a mutant in its initializer runs those and not
  every test. It still gets a fresh process. See [static-mutants.md](static-mutants.md#how-they-are-tested).
- **Tests are compiled ahead of time.** A new test process spent most of its time in the just-in-time compiler. The sandbox's copy of the assemblies is now compiled to
  machine code with crossgen2, the compiler behind `PublishReadyToRun`, while the project loads. The first run fetches it from NuGet
  (26 MB). The result is kept in `mutate.net/precompiled` in the user's local data folder, at most 512 MB, so later runs only compile what changed. Your build
  output is not touched. Without a network the tests run as before, and `--no-precompile` (`"precompile": false`) turns it off.
- **Endless loops and endless recursion end sooner.** See [loop-detection.md](loop-detection.md#c-and-f).
- **More hosts while cores are idle.** C# and F# runs now also look at the cores every second, and go up to three hosts per core (at most 24) where they stopped at two.
  `Bank.Application` with all tests took 82 s with 12 hosts and 105 s with 8. This costs memory: 5 GB instead of 3.7 GB. Nothing is added when memory is over
  70% full, and `--concurrency` fixes the number.

### Large real projects

On five open source projects ([the list](real-projects.md)) Mutato was 6 to 27 times as fast as mutate.net, with under half the mutants. The samples did not show that: their
suites are small. Four things took the time, each measured on its own on 4 cores with 4 test processes:

- **The project was built as Debug, so the compiler of .NET left the mutated code as it was.** Each check whether a mutant is active was then a call that was never
  inlined. mutate.net now removes the assembly's `DebuggableAttribute` in its own copy; your build output stays as it is. All tests of MoreLINQ in a warm process:
  1.15 s instead of 4.6 s; of Scriban: 1.9 s instead of 3.3 s. When a test fails without a mutant because of that, for example one that looks at its stack trace, the run
  starts again with the code as it was built.
- **NUnit found every test again for each request**, 59 ms with the 2,400 tests of MoreLINQ and 25 ms on Scriban. Its adapter can look only for the tests it is asked for (`PreFilter`),
  3 to 6 ms, but then misses tests with a name of their own, 36% of them in MoreLINQ. mutate.net corrects that in its copy of `nunit.framework.dll`, and asks
  again without the filter for a test that is not found all the same.
- **Tests shared their coverage in groups above 256 tests**, so a mutant that survived also ran tests that never reach it. Where a request costs little (xUnit, MSTest and
  now NUnit) every test up to 5,000 has coverage of its own. The coverage pass takes 2 to 4 s longer, and the tests of YamlDotNet's `Parser.cs` and Scriban's
  `ScriptBinaryExpression.cs` a third less time.
- **A mutant that hangs kept a process waiting for 30 s** in projects whose tests start threads, such as Polly. It is 10 s now: the second look tells a slow machine from a mutant that hangs.
  The kills that such a process had found were in doubt, as nobody could ask it any more whether it was sound. A test that has passed since with another mutant now settles that.

| Part of a project | Test time before | Now | Verdicts that differ |
| --- | ---: | ---: | ---: |
| Scriban, `ScriptBinaryExpression.cs` | 249 s | 165 s | 0 |
| YamlDotNet, `Parser.cs` | 268 s | 163 s | 0 |
| Mapster, `CollectionAdapter.cs` | 231 s | 181 s | 0 |
| Polly, `RetryResilienceStrategy.cs` | 207 s | 133 s | 0 |

A fifth change came after these. **A mutant in code that fills a cache ran every test**, each time in a new process, because a coverage pass in one process cannot tell which tests
need that code. In Mapster those were 2,985 mutants. Now each test runs once more in a process of its own, 368 processes in 25 s, and half of these mutants turn out to need
51 tests or fewer. [How it works](static-mutants.md#how-they-are-tested).

| Whole project, 4 processes, median of 3 runs | Before all five changes | Now | Mutato 0.9.15 | Verdicts that differ between the runs |
| --- | ---: | ---: | ---: | ---: |
| MoreLINQ | 298 to 315 s | 159 s | 27 s | 0 of 4,665 |
| Polly | 1,311 to 1,564 s | 837 s | 55 s | 1 of 2,006 |
| Mapster | 1,571 to 1,804 s | 1,186 s | 212 s | 0 of 4,689 |
| YamlDotNet | 2,242 s | 1,362 s | 573 s | 1 of 10,912 |
| Scriban | 2,092 to 2,279 s | 1,211 s | 251 s | 0 of 21,355 |

These runs compare the same machine on the same day, without the two guards for [mutants that depend on threads](racing-tests.md), which came last. The guards find both verdicts that differ
here, and they cost next to nothing: on another day Mapster took 1,571 s without them and 1,532 s with them. Cloud machines are not equally fast every day, so the newest runs of
all three tools, made on one day, are in [comparison.md](comparison.md#three-tools-on-five-open-source-projects). There Mutato is 2.4 to 13 times as fast as mutate.net, with under
half the mutants.

What is left: a mutant that survives runs every test that reaches it. In Mapster many tests reach most of the code, and they depend on their order, so a survivor takes a new process
and up to 6 s, and a kill has to be checked.

### Little memory

C# and F# runs start only as many test hosts as fit in the memory of the machine or the container, also with `--concurrency`. About a tenth stays free. When
memory gets short, idle hosts end, and a test project that needs a host gets the place of an idle one of another project. If the system ends a
host all the same, its mutant is tested again with fewer hosts, and one more may run after each minute without a loss. The run says "memory is short" with the
number of hosts. A mutant that fills the memory by itself is stopped at a [memory limit](loop-detection.md#c-and-f), and the run goes on.

`Bank.Application` with all tests, on 4 cores:

| Memory | Before | Now |
| ---: | --- | --- |
| No limit | 93 s | 84 s |
| 1.5 GB | the system ended the run | 3 min 1 s |
| 1 GB | the system ended the run | 3 min 15 s |

When not even one host can stay, the run stops with exit code 4, keeps its verdicts and says how much memory there is. Below about 900 MB it warns at
the start: the system can then end mutate.net itself, which no program can report.

What is left on fast unit tests is the request itself: Mutato calls xUnit inside its worker process, and mutate.net sends each request over
Microsoft.Testing.Platform.

## Speed and memory in Preview 9

Medians of three runs each on one Linux machine with 4 cores (2026-12-29 and 30), except for the loading times, one run each, and
preview8 on the React module, two runs. The raw results are in
`bench/results/2026-12-30-speed-memory.jsonl`. The runs of every language with the final code are in [benchmarks.md](benchmarks.md#the-two-samples-in-every-language).

| What | Preview 8 | Preview 9 | StrykerJS 10.2.0 |
| --- | ---: | ---: | ---: |
| TypeScript Calculator, whole run | 57.2 s | 45.4 s | 48.0 s |
| the same, per mutant | 79 ms | 63 ms | 73 ms |
| the same, peak memory | 5.3 GB | 1.4 GB | 1.9 GB |
| Bank React module, whole run | 208.5 s | 153.5 s | 176.5 s |
| the same, per mutant | 465 ms | 343 ms | 477 ms |
| `Bank.Application`, all tests | 84 s | 85 s | |
| the same, peak memory | 5.4 GB | 3.7 GB | |
| C# Calculator, whole run | 16.2 s | 24.7 s | |
| the same, peak memory | 2.7 GB | 2.1 GB | |
| Loading `Mutate.Cli` (its mutants made and compiled) | 6 min 48 s | 41 s | |
| Loading `Mutate.Core`, `Mutate.CSharp`, `Mutate.Mtp` | 34 to 43 s | 17 to 24 s | |

mutate.net makes 721 and 448 mutants there, StrykerJS 654 and 370. Every mutant ends as before; only killed against hit limit moves, as from run to run.

What changed:

- **Vitest ran on after a failure, into endless loops.** It puts the test files of a run in an order of its own, and a request to stop comes too late when the next
  test never ends. 14 mutants of the Calculator waited for the time limit although a test had found them. The files now run in mutate.net's order, and the test
  process stops itself at the first failure. That was most of the memory too: such loops fill it.
- **Node.js keeps the compiled code of Vitest,** which starts a process for each test file ([where](javascript-test-runners.md#what-happens-to-the-project)).
- **Mutants that do not compile are found by halving.** They were taken out one by one, with a compiler run for each. Now half of a member's mutants is tried at a time,
  on all cores.
- **Small test hosts.** .NET lets a process fill a large part of the processor's cache before it cleans up its short-lived objects. That suits one big process, not a dozen small ones.
  C# and F# test hosts now clean up every 16 MB. Set `DOTNET_GCgen0size` yourself, in the environment or the `.runsettings`, and yours counts.
- **Endless loops end sooner in their [second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed).** The second looks are new in preview 9.
  They took 28 s of the TypeScript Calculator's run at first and take 8 s now, because the loop ends itself and the warm Vitest process stays. In C#, where a new process
  starts faster, it is 7 s instead of 8 s. They are why the C# Calculator takes longer than in preview 8: 44 of its 604 mutants never end, and the score now rests on them.

### The C# Calculator on Windows

The time for its mutants went from 4.3 s to 5.1 s when [the new test order](#the-tests-that-matter-first) came. That was measured with 8 of the 16 threads of a
desktop PC (i7-11700K). On the same PC, in ten rounds with both versions side by side, the test order cost nothing: 5.5 s before it, 4.9 s after it. The PC is slower
than it was on that day, or busier: other programs took 25 to 94% of its processor time. **4.3 s is not reached with any version there now.**

The rounds did show another loss, from the code that shares scarce memory. It asked for the memory of every running test host whenever another one started, and on Windows .NET answers
that by listing every process and thread of the machine, 9 ms each time. With two test projects and 16 hosts each, the second project
waited until the first was done. mutate.net now asks Windows for that one process, in 0.05 ms:

| Medians of 5 rounds | Before | Now |
| --- | ---: | ---: |
| 8 threads: mutants | 6.5 s | 5.5 s (5.5 s before the new test order, in the same rounds) |
| 8 threads: whole run | 17.1 s | 15.8 s (15.6 s) |
| 16 threads: coverage pass | 7.1 s | 4.7 s |
| 16 threads: mutants | 6.7 s | 8.4 s |
| 16 threads: whole run | 20.6 s | 19.9 s |

With 16 threads the hosts now look less busy during the coverage pass, 56% instead of 92%, so the run goes up to 24 hosts, and these are more than so small a project can use.
`--concurrency 16` avoids it. These rounds were run before the second look
came in, which takes about 6 s of the run on 8 threads: 19.2 s in all.

## The tests that matter first

In the full run of `Mutate.CSharp` (8,077 mutants, 1,131 tests), the 1,798 mutants that need a fresh process took 84% of the test time. Each ran every test in
one request, although all of them were killed, 805 by a single test. Starting their processes took only 0.1 to 0.2 s each. For preview8, C# and F# runs
changed in four ways:

- **Stages inside the fresh process.** Such a mutant now runs in [stages](#what-changed-1) too, all in the same process with the mutant active throughout. The
  tests that reach other mutants of its file go first. Its own coverage says little, since chance decides which test runs the code first.
- **Tests that killed in the same file go first.** At most three, and each only when its share of the file's kills is worth its own time: a slow test
  that kills now and then would cost more, in front of the fast ones, than it saves.
- **A verdict that is checked again** starts with the test that killed before.
- **Fewer threads when the cores are busy.** xUnit v3 runs as many tests at once as there are cores, in every host. When the coverage pass keeps at least 60% of
  the cores busy, each host gets its share of them. mutate.net writes that into the copy of `xunit.runner.json` in its sandbox. A
  `maxParallelThreads` of your own, there or in `CollectionBehavior`, stays as it is.

It also showed that stages had been off on some suites since the coverage pass got faster: tests too fast to report a time left no fixed cost to measure, and "none" was read as "not measured".

The order never decides that a mutant survives, since that still takes every test. It can decide between `Killed` and `HitLimit` or `Timeout`, when one test fails
and another never ends: whichever comes first ends the run, as before. All three count as killed, so the score stays the same.

The mutant phase, median of three runs (five for the F# Calculator), 4 vCPUs, before and after:

| Project | Before | After |
| --- | ---: | ---: |
| `Mutate.CSharp`, only `CultureMutator.cs` (62 mutants) | over 347 s (stopped) | 28.9 s |
| `Mutate.CSharp`, only `StatefulMutator.cs` (47 mutants) | 75.0 s | 16.5 s |
| `Mutate.Php` | 210.7 s | 166.0 s |
| `Mutate.Core`, 600 mutants | 72.0 s | 51.5 s |
| `Mutate.Rust` | 102.5 s | 100.1 s |
| `Bank.Application`, F#, all tests | 60.1 s | 40.6 s |
| `Bank.Application`, C#, all tests | 67.3 s | 59.3 s |
| `Bank.Domain`, F#, all tests | 28.1 s | 28.6 s |
| `Bank.Domain`, C#, all tests | 23.2 s | 25.2 s |
| `Bank.Domain`, C#, NUnit on VSTest | 7.7 s | 7.9 s |
| Calculator, C#, unit and integration tests | 4.7 s | 3.3 s |
| Calculator, F#, all tests | 5.9 s | 5.8 s |

- **Not everything gains.** The C# `Bank.Domain` got 2 s slower: its survivors and the mutants only a slow test kills now pay for more requests. `--test-stages 1` goes back to one.
- **Times still vary** for a mutant that only a test far from its file notices: one of the three runs of `StatefulMutator.cs` took 34.7 s.
- **Verdicts:** no mutant that every run before the change killed survived every run after it, or the other way round. Those that differ between runs differ between
  runs of the old version too, or changed between `Killed` and `HitLimit` or `Timeout` as described above.
- Next to Mutato, preview8 was measured with this change on 2026-12-27 ([numbers](benchmarks.md#next-to-mutato)). Every run but the stopped one is in [2026-12-26-test-order.jsonl](../bench/results/2026-12-26-test-order.jsonl).

On Windows (8 of the 16 logical CPUs of a desktop PC), median of three runs, ten for the Calculator:

| Project | Before | After |
| --- | ---: | ---: |
| `Mutate.CSharp`, only `StatefulMutator.cs` (47 mutants) | 154.2 s | 24.7 s |
| `Bank.Application`, F#, all tests | 94.9 s | 96.0 s |
| `Bank.Application`, C#, all tests | 96.6 s | 97.6 s |
| Calculator, C#, unit and integration tests | 4.3 s | 5.1 s |

The mutants that need a fresh process gain as much as on Linux. The Bank gains nothing: a request has a measurable fixed cost there, so its tests already ran in
stages before, and over 80% of the time goes to survivors, which run every test. The Calculator was slower in 8 of 10 pairs of runs, by
about 0.8 s; the cause is not known. The verdicts were the same but for the mutants that also change between runs of one version.

## mutate.net on its own code

The run of 2026-12-24 over the whole solution (preview7, 24,279 mutants, 99.3% killed) shows where time goes when a project has hundreds of real tests.
**The 12 runs took 3 h 24 min.** The table with every project's result is in [benchmarks.md](benchmarks.md#mutatenet-on-its-own-code). Two days later, with more tests and
mutators, `Mutate.CSharp` alone took 4 h 14 min, before [the new test order](#the-tests-that-matter-first).

| Project | Mutants | Run time | Per mutant run |
| --- | ---: | ---: | ---: |
| `Mutate.Core` | 4,589 | 6 min 29 s | 0.08 s |
| `Mutate.Mtp` | 2,151 | 19 min 37 s | 0.51 s |
| `Mutate.CSharp` | 5,731 | 1 h 22 min | 0.88 s |
| `Mutate.FSharp` | 3,033 | 26 min 21 s | 0.52 s |
| `Mutate.JavaScript` | 509 | 22 min 43 s | 2.52 s |
| `Mutate.Rust` | 539 | 2 min 55 s | 0.32 s |
| `Mutate.Go` | 454 | 4 min 26 s | 0.57 s |
| `Mutate.Python` | 725 | 8 min 46 s | 0.71 s |
| `Mutate.Cli` | 4,745 | 17 min 10 s | 0.22 s |
| `Mutate.Tool` | 12 | 38 s | 2.92 s |
| `Mutate.Dashboard` | 1,364 | 2 min 58 s | 0.13 s |
| `Mutate.Runtime` | 427 | 9 min 45 s | 1.27 s |
| **All** | **24,279** | **3 h 24 min** |  |

- **What the tests do decides the time, not the number of mutants.** `Mutate.Core` has fast unit tests and needs 0.08 s per mutant.
  `Mutate.CSharp` has only a quarter more mutants but takes 13 times as long: its tests compile C# with Roslyn.
- **Processes and timeouts cost most per mutant.** The tests of `Mutate.JavaScript`, `Mutate.Mtp` and `Mutate.Python` start Node.js,
  test hosts or Python, and have the most timeouts for their size: 32 of the 541 mutants in the full run of `Mutate.JavaScript` waited for one.
- **Compiling the mutants of a big project is still slow.** Placing and compiling the 4,800 mutants of `Mutate.Cli` took 4 min 37 s, on
  one core, before the first mutant ran. That is a quarter of its run, and the next thing to speed up.

## JavaScript test runners

How long the runners added in 1.0.0-preview7 take per phase, from `--timings`: the TypeScript calculator (46 mutants,
7 tests), 4 vCPU Linux container, 2 processes at once (the default there), no caches, median of 3 runs after a
warm-up, 2026-12-22. Next to StrykerJS they are in
[benchmarks.md](benchmarks.md#the-other-javascript-test-runners-next-to-strykerjs).

| Runner | Analyze | Coverage | Mutants | Total |
| --- | ---: | ---: | ---: | ---: |
| Jasmine 7 | 143 ms | 390 ms | 467 ms | 1,152 ms |
| Cucumber 13 | 137 ms | 458 ms | 782 ms | 1,564 ms |
| Mocha 12 | 136 ms | 608 ms | 750 ms | 1,690 ms |
| Karma, Chromium | 139 ms | 1,436 ms | 1,446 ms | 3,174 ms |
| Tap (`node:test`) | 114 ms | 337 ms | 2,841 ms | 3,527 ms |
| Command, `npm test` | 107 ms | 607 ms | 17,921 ms | 18,811 ms |

- **Mocha, Jasmine and Cucumber** load the framework, the TypeScript loader and the tests once per worker process
  and switch mutants in memory. A new worker is needed only for a static mutant, or after a mutant ended the process.
- **Karma** pays for the server and the browser once per process, in the coverage phase, and then reloads the page for
  each run.
- **Tap** starts a Node.js process per test file and mutant, so start-up is most of the mutant phase. Coverage is per
  file: many small test files let a mutant run fewer tests, but each costs a process.
- **Command** runs everything for every mutant and was measured before it had a hit limit, so the two endless loops of
  this sample waited out their time limit. Now the command's own processes count and stop them. Prefer any other runner that fits the project.

### Tuning

- JavaScript starts with a process per two logical cores and gets more, up to one per core, when cores sit idle. Before that
  change, with the command runner on 4 cores, `--concurrency 3` cut the run from 19.0 s to 14.9 s.
- `--test-node-args "--import tsx"` applies to every test process. With Tap a slow loader is paid for in each one.

### What is left

- A higher starting concurrency for the Tap and command runners, whose processes are short-lived. They start with half the cores
  and get more only after a second or more with idle cores.
- Tap could keep processes warm for test files that allow it.

## The dashboard's image and program

The image went from 313 MB to 133 MB by moving from `aspnet:11.0` (258 MB) to `aspnet:11.0-resolute-chiseled` (129 MB)
and by keeping only the linux-x64 and linux-arm64 builds of SQLite, of the 31 platforms its package carries.
The app inside is portable IL, compiled once, so an arm64 image is built on an amd64 machine without emulation.

The stand-alone program is a single file but not trimmed or compressed: compressing it would shrink its 106 MB on disk
but adds decompression to every start, and the archives it ships in are compressed already. Its start time, memory and
size are in [benchmarks.md](benchmarks.md#the-dashboard).

## Delayed acknowledgements on Linux

Every run request to a Microsoft.Testing.Platform host took 40 ms more than its tests on Linux, whatever the framework
(found with TUnit, 2026-12-22). A host writes each message as two small packets, the header and the body. Its socket
holds the second back until the first is acknowledged (Nagle's algorithm), and Linux delays an acknowledgement by
40 ms when the receiver has nothing to send. The host's end is Microsoft.Testing.Platform's code, so mutate.net changes its own: it
asks for immediate acknowledgements (`TCP_QUICKACK`) with each request and again with each update that arrives
(`src/Mutate.Mtp/QuickAck.cs`), because the kernel drops the setting on its own. Windows, macOS and
VSTest hosts are unchanged, and were not measured.

- **Per request**: a surviving mutant on Calculator went from 42 ms to 7 ms of host time, and killed mutants on Mutate.Core
  from 64 ms to 42 ms.
- **Fixed host count**: Mutate.Core with `--concurrency 4` went from 71.9 s to 54.5 s, 1.3 times as fast.
- **Automatic host count**: no faster. The wait left the cores idle, and the coverage pass answered that with more
  hosts: on Mutate.Core it saw 50% of the cores busy and went from 4 hosts to 8. It now sees 78% and starts 6, for the
  same wall time (about 50 s) with 1.85 GB of memory instead of 2.30 GB. The cores are the limit either way.
- **Slow tests**: on Bank a survivor takes a second, so 40 ms does not show (195.7 s before and after).

TUnit hosts also wrote an HTML and a JSON report after every request; those are switched off. The numbers are in
[benchmarks.md](benchmarks.md#tunit-and-faster-test-requests-preview7).

## FsCheck and CsCheck tests

Property-based tests take their inputs from the clock, so what a mutant's run finds is partly chance. Measured on
2026-12-22 (4 vCPUs, Ubuntu 24.04) on a small library with one branch that about 1 input in 150 reaches, tested by two
MSTest properties of 100 inputs each, 8 runs per row:

| Tests | Tool | Mutants | Verdicts that changed between runs | Score, lowest to highest |
| --- | --- | ---: | ---: | --- |
| CsCheck 5.0.2 | mutate.net | 14 | 0 | 21% |
| CsCheck 5.0.2 | mutate.net, `--property-seed random` | 14 | 6 | 21 to 36% |
| CsCheck 5.0.2 | Stryker.NET 5.2.0, VSTest runner | 11 | 5 | 18 to 36% |
| FsCheck 3.3.4 | mutate.net | 14 | 0 | 64% |
| FsCheck 3.3.4 | mutate.net, `--property-seed random` | 14 | 3 | 57 to 64% |
| FsCheck 3.3.4 | Stryker.NET 5.2.0, VSTest runner | 11 | 3 | 45 to 55% |

The seed does not make a test stronger: the CsCheck score is the low end of what random inputs give, because seed 0
does not reach the branch within 100 inputs. It makes the score repeatable, and the survivors say which case the
generator should reach more often.

What else such tests changed in the runner:

- **Hit counts that vary.** The coverage pass runs each test twice, and code that runs less often the second time
  marks its mutants for a fresh test host each, since something stayed in the process. `Faster` and `SampleParallel`
  run code as often as time and the scheduler decide, so in 2 of 10 runs of the CsCheck sample about 30 mutants got a fresh
  host for nothing, and a run took 35 s instead of 15 to 19 s. In projects with such tests only code that is no
  longer reached at all counts now; the 20 runs since took 13.7 to 20.0 s.
- **The time limit** is 10 s plus 1.5 times the tests' time in projects with parallel or performance tests (30 s up to preview8, when nobody looked again at a mutant
  that a limit had stopped).
  `SampleParallel` takes 3 to 8 s with a test host on every core, against under 1 s alone, and passed the usual 5 s now and then.
- **`property.performance.slow-down`** wraps the whole method, mutant switches included. Slowing a clean copy of the
  body, as other mutants are placed, had no effect on short loops: in a loop that adds up numbers the
  switches took about 85 times as long as the loop itself.

## Architecture tests

Architecture tests read the compiled assembly, so their `arch.*` mutants ([architecture-tests.md](architecture-tests.md))
cannot share one build behind the run-time switch, and cannot share a process either: NetArchTest and ArchUnitNET keep
what they read. What keeps them affordable:

- **No compiling.** A mutant is a Mono.Cecil edit of the original assembly, made when a host is free to test it. Finding
  the mutants takes less than 0.1 s on the Calculator, 0.16 s on the Bank's `Bank.Application` and 0.39 s on `Mutate.CSharp` (620 KB). With `arch.*` excluded,
  or no architecture tests, the step is skipped.
- **One mutant per group of similar types**, so their number follows the design (namespaces, suffixes, projects) and not
  the number of types: 133 on `Mutate.CSharp` with the default profile.
- **Only the architecture tests run**, in one request, on `--concurrency` sandboxes that are reused: between two
  mutants only the changed assembly is written.
- **Verdicts are cached by design.** Editing a method body reuses them all.

What is left is starting a test process per mutant and loading the libraries in it: about 0.26 s per mutant with 4 hosts
on 4 cores ([figures](benchmarks.md#architecture-mutants)). To spend less, exclude single ids
(`--exclude-mutator arch.make-public`), use `--max-mutants`, or keep the strong profile for a nightly run. `--timings`
shows the start-ups as `host start (architecture)`.

## Blazor components

`.razor` files need no second compile or extra pass. Razor's source generator already runs when the project is loaded;
its output is mutated in place, in the same single build as the `.cs` files. What is added is reading each `.razor` file once and
matching the generated code to it, one file per core.

On the Bank's `Bank.Operations` (4 vCPUs, 196 mutants, all in `.razor` files), one run with `--timings` on 2026-12-26:

| Phase | Time |
| --- | ---: |
| Load (MSBuild, Razor's generator included) | 4,036 ms |
| Generate, `.razor` matching included | 310 ms |
| Place and emit | 499 ms |
| Coverage pass (bUnit tests) | 983 ms |
| Test 195 mutants | 882 ms |

- A cached load still has to run Razor's generator: about 1.1 s on this sample, against 4.0 s through MSBuild.
- Adding a `.razor` or `.cshtml` file now drops the cached compiler inputs, as adding a `.cs` file does.
- A project without `.razor` files pays one file-name check per generated file.
- All the markup of a component is one method, so an edit to it tests that component's markup mutants again.
