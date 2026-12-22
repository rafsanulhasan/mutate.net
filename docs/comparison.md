# mutate.net next to other mutation testing tools

How mutate.net compares with the other mutation testing tools for .NET on NuGet, and with StrykerJS for
JavaScript/TypeScript: what each tool is, which mutators it has, how fast it runs on the same projects, and what
mutate.net could take from each. Measured on 2026-12-21 with dotnet-mutate 1.0.0-preview3; mutate.net was measured
again with 1.0.0-preview5 on the same machine (rows marked preview5), and with 1.0.0-preview6 on a large
banking-style solution (2026-12-22, rows marked preview6). On 2026-12-22 a local build of 1.0.0-preview7, which is
**not published yet**, was measured next to preview6, Stryker.NET 5.2.0 and StrykerJS 10.2.0 on one machine:
[those are the current numbers](#preview7-current-numbers). The feature table shows what each preview added.

## Summary

- **Only Stryker.NET is a real competitor for C#.** mutate.net preview7 (not published yet) is 4.5× faster than
  Stryker.NET 5.2.0 on a large banking-style project (205 s against 918 s), 3.4× on Mutate.Core (68 s against
  232 s), 2.3× on a small VSTest project (9.0 s against 20.6 s) and 1.6× on the Calculator sample (10.1 s against
  16.4 s), with more mutants tested each time.
- **preview7 is about as fast as preview6** (0.9 to 1.1× on every project). It adds features, not speed: VSTest
  support, more JavaScript test runners, kill confirmation, suggested tests, and TOON and PDF reports.
- **Of the other C# engines, two failed on Mutate.Core** (FrameShift, stryker-netx) and Walker covered only 105
  mutants in 5 minutes. Faultify does not run on Linux and has had no release since 2021. The rest are wrappers
  around Stryker.NET, a report reader, an LLM test generator and an F#-only tool (mutate.net supports F# itself since preview6).
- **On the JavaScript samples preview7 is 1.2× faster than StrykerJS 10.2.0 on Vitest** (3.4 s against 4.1 s) **and
  2.3× on Jest** (3.3 s against 7.5 s). preview3 was slower than StrykerJS on both, because it waited out two
  endless loops; the hit limit of preview5 (idea 1 below) fixed that.
- **preview7 runs every test runner StrykerJS supports.** On the same sample it is 1.6× faster than StrykerJS on
  Mocha, 1.7× on Cucumber, 2.3× on Jasmine and 3.5× on Karma, level on Tap, and slower with a plain test command
  (19.0 s against 15.3 s), where it runs two commands at once and StrykerJS three.
- **On the large solution preview6 was measured at 5.1× Stryker.NET** (197 s against 995 s on a generated
  banking-style solution with 368 tests and slow end-to-end tests). preview5 was only 1.6× faster there, close to
  the 1.0 to 1.5× a user measured on a real enterprise solution: too few test hosts, and kills that waited for slow
  tests. preview6 fixes both (one host per core, raised when hosts wait on I/O, and test stages).
- **FsCheck and CsCheck tests get the same generated inputs in every run** (preview7), which Stryker.NET does not do:
  on a small library where few inputs reach one branch, no verdict changed in 8 runs, against 5 of 11 with
  Stryker.NET 5.2.0 on CsCheck and 3 of 11 on FsCheck. See [performance.md](performance.md#fscheck-and-cscheck-tests).
- **mutate.net has the most C# mutators** (227 ids by default, 268 with `--mutator-profile all`, plus 37 IL
  mutators and, in preview7, 13 for architecture tests, against Stryker.NET's 26), and supports
  Stryker.NET's mutation levels.
  For JavaScript it has 72 ids against StrykerJS's 18 mutators, regex mutators included since preview5.
- **preview5 adopted the five top ideas** below (hit limit, thresholds, the Stryker report format, JS regex
  mutators, solution-wide runs) and added an own dashboard, IL mutation of generated code, a portable incremental
  file and a test filter. **preview6 adopted ideas 6 to 11 and 13**: agent and CI output, budgets, static
  mutants, equivalent-mutant filters, a stronger mutator profile, a TypeScript checker and F# support. **preview7
  adopts the last two**, 12 and 14: kill confirmation and suggested tests. It also brings the F# mutators level with C#
  (223 ids with every profile, against 30 in preview6 and Sabota's 9 categories).

## How it was measured

- **Machine:** a cloud container with 4 vCPUs on Ubuntu 24.04, .NET SDK 11.0.101, plus the .NET 10.0.16 runtime and
  SDK 10.0.405 (stryker-netx and the VSTest tools need them), Node.js 22.23.5. This is not the machine in
  [benchmarks.md](benchmarks.md) (an 8-core i7), so the absolute numbers differ. Compare the ratios.
- **Method:** whole runs through `bench/measure_run.py`, from a clean checkout (`git clean -xfd`) so that each run
  includes its own build, median of 5 runs after one warm-up run. CPU and memory are summed over every process
  the run starts.
- **Projects:** `samples/Calculator` (2 files, 48 lines, 6 tests), `src/Mutate.Core` with `tests/Mutate.Core.Tests`
  (14 files, 1,352 lines, 30 tests) at commit c02987b, and `samples/js-calculator` (Vitest) and
  `samples/jest-calculator` (Jest), 41 lines and 7 tests each.
- **Settings:** mutate.net with `--no-cache --no-result-cache` for C# and `--no-result-cache` for JavaScript;
  Stryker.NET with `--test-runner mtp`; StrykerJS with `coverageAnalysis: perTest` and no checker, in copies of the
  samples with `@stryker-mutator/core` and the runner plugin added. Every other tool ran with its defaults.
- **VSTest copies:** both C# projects use xUnit v3 on Microsoft.Testing.Platform. stryker-netx, Walker,
  StrykerRunner and Faultify drive VSTest only, so they ran on a copy with `Microsoft.NET.Test.Sdk` and
  `xunit.runner.visualstudio` (xUnit v2 for Calculator; xUnit v3 with `IsTestingPlatformApplication=false` for
  Mutate.Core, whose tests use `TestContext`). For stryker-netx, Mutate.Core also had to target only `net10.0`.
- **Walker** mutates only lines changed in a git diff, so its copies had a base commit with empty source files and
  a second commit adding the code, run with `--base HEAD~1 --max-mutants 5000 --timeout 2400`.
- **FrameShift** needs a built test output and the list of source files; its times include that `dotnet build`.
  The generated `GlobalUsings.g.cs` had to be passed as a source, because it does not read implicit usings.

## Speed

### preview7 (current numbers)

Measured on 2026-12-22 with a Release package built from the local preview7 branch (commit 210d5d6, not published
yet). Every tool ran on the same container (4 vCPUs, 2.3 GHz Xeon, Ubuntu 24.04, .NET SDK 11.0.101, Node.js 22.24.0), one
run at a time, each from a clean checkout and with no cached results. Medians of 5 runs after a warm-up; Mutate.Core
3 runs after a warm-up (Stryker.NET 2 runs without one); Bank 3 runs without a warm-up (Stryker.NET 1 run).

| Project | Tool | Mutants tested | Killed | Wall time | CPU time | Peak memory | vs Stryker |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Bank.Application (368 tests) | **mutate.net 1.0.0-preview7** | 3,235 | 2,427 | **205.2 s** | 371.2 s | 3.84 GB | **4.5×** |
| Bank.Application | mutate.net 1.0.0-preview6 | 3,235 | 2,427 | 211.5 s | 380.5 s | 3.86 GB | 4.3× |
| Bank.Application | Stryker.NET 5.2.0, MTP runner, `--mutation-level Complete` | 2,411 | 1,526 | 917.8 s | 334.9 s | 2.06 GB | |
| Mutate.Core (180 tests) | **mutate.net 1.0.0-preview7** | 2,273 | 1,630 | **67.7 s** | 213.8 s | 3.82 GB | **3.4×** |
| Mutate.Core | mutate.net 1.0.0-preview6 | 2,273 | 1,627 | 71.8 s | 220.0 s | 4.15 GB | 3.2× |
| Mutate.Core | Stryker.NET 5.2.0, MTP runner | 1,565 | 1,026 | 232.0 s | 421.7 s | 7.12 GB | |
| VsTest/Pricing, xUnit v2 on VSTest (6 tests) | **mutate.net 1.0.0-preview7** | 24 | 21 | **9.0 s** | 15.1 s | 1.02 GB | **2.3×** |
| VsTest/Pricing | mutate.net 1.0.0-preview6 | cannot run VSTest | | failed | | | |
| VsTest/Pricing | Stryker.NET 5.2.0, VSTest runner | 18 | 17 | 20.6 s | 36.3 s | 1.00 GB | |
| Calculator (7 tests) | **mutate.net 1.0.0-preview7** | 30 | 22 | **10.1 s** | 18.8 s | 1.01 GB | **1.6×** |
| Calculator | mutate.net 1.0.0-preview6 | 30 | 22 | 10.7 s | 21.8 s | 1.03 GB | 1.5× |
| Calculator | Stryker.NET 5.2.0, MTP runner | 18 | 13 | 16.4 s | 22.5 s | 758 MB | |
| js-calculator, Vitest (7 tests) | **mutate.net 1.0.0-preview7** | 36 | 28 | **3.4 s** | 6.7 s | 509 MB | **1.2×** |
| js-calculator, Vitest | mutate.net 1.0.0-preview6 | 36 | 28 | 3.8 s | 7.5 s | 509 MB | 1.1× |
| js-calculator, Vitest | StrykerJS 10.2.0 | 37 | 28 | 4.1 s | 10.4 s | 836 MB | |
| jest-calculator, Jest (7 tests) | **mutate.net 1.0.0-preview7** | 36 | 28 | **3.3 s** | 7.0 s | 649 MB | **2.3×** |
| jest-calculator, Jest | mutate.net 1.0.0-preview6 | 36 | 28 | 3.0 s | 6.6 s | 646 MB | 2.5× |
| jest-calculator, Jest | StrykerJS 10.2.0 | 37 | 28 | 7.5 s | 21.8 s | 2.08 GB | |

- **preview7 and preview6 are equally fast** within what runs differ by on this machine (Calculator runs spread over
  9 to 12 s for both). preview7's work went into features.
- **These replace the ratios in the tables below, they don't extend them.** Mutate.Core has grown since the preview6
  table (2,273 mutants tested, then 1,793), and this container is a different one. The 5.1× and 4.7× of preview6 are
  4.3× and 3.2× here, measured with the same preview6 package.
- **The whole Bank solution** (`--solution`, all three projects, 3,953 mutants tested) took preview7 379.0 s and
  preview6 386.5 s, one run each. The rows above mutate Bank.Application only, as the preview6 table does.
- **Kill confirmation** (`--confirm-kills`, off by default) took about 2 s on Mutate.Core: 1,629 kills
  confirmed, no flaky test found, 70 s for the whole run instead of 68 s (2 runs).
- **FsCheck and CsCheck projects** (`samples/PropertyBased`, medians of 5 runs): 19.3 s for 108 mutants on the CsCheck
  tests (Stryker.NET 16.6 s for 39) and 9.9 s for 45 on the FsCheck tests (Stryker.NET 13.5 s for 19). Details in
  [benchmarks.md](benchmarks.md#fscheck-and-cscheck-tests).
- **Architecture tests** (`samples/Architecture`, 11 tests, on a container of the same size, medians of 3 runs):
  9.2 s with the default `arch.*` mutators, 10.7 s with the strong ones, 4.5 s without them. Stryker.NET 5.2.0 takes
  10.6 s there (1 run) and makes no mutants for such tests. Before preview7 mutate.net stopped on this sample, because a
  rule over every type saw its switch types.
- The other C# tools were not run again; their numbers are in the preview3 table.

### preview7, the other JavaScript test runners

The TypeScript calculator again (7 tests), once per runner, on 2026-12-22: a 4 vCPU container, Release build of the
local `preview7-js-runners` branch, no caches, StrykerJS with `perTest` coverage and its default concurrency, median of
5 runs after a warm-up. It is another container than the table above, so compare only within this table.

| Project | Tool | Mutants tested | Killed | Wall time | CPU time | Peak memory | vs StrykerJS |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| mocha-calculator, Mocha 12 | **mutate.net 1.0.0-preview7** | 36 | 28 | **1.68 s** | 3.4 s | 374 MB | **1.6×** |
| mocha-calculator, Mocha 12 | StrykerJS 10.2.0 | 37 | 28 | 2.64 s | 6.0 s | 534 MB | |
| jasmine-calculator, Jasmine 7 | **mutate.net 1.0.0-preview7** | 36 | 28 | **1.07 s** | 1.6 s | 368 MB | **2.3×** |
| jasmine-calculator, Jasmine 7 | StrykerJS 10.2.0 | 37 | 28 | 2.44 s | 5.6 s | 496 MB | |
| karma-calculator, Karma | **mutate.net 1.0.0-preview7** | 36 | 28 | **3.29 s** | 5.7 s | 2.34 GB | **3.5×** |
| karma-calculator, Karma | StrykerJS 10.2.0 | 37 | 28 | 11.64 s | 11.5 s | 4.82 GB | |
| cucumber-calculator, Cucumber 12 | **mutate.net 1.0.0-preview7** | 36 | 28 | **1.62 s** | 2.6 s | 395 MB | **1.7×** |
| cucumber-calculator, Cucumber 12 | StrykerJS 10.2.0 | 37 | 28 | 2.76 s | 6.2 s | 548 MB | |
| tap-calculator, Tap | **mutate.net 1.0.0-preview7** | 36 | 28 | **3.54 s** | 8.3 s | 347 MB | **1.0×** |
| tap-calculator, Tap | StrykerJS 10.2.0 | 37 | 28 | 3.50 s | 9.7 s | 716 MB | |
| mocha-calculator, command `npm test` | **mutate.net 1.0.0-preview7** | 46 | 28 | **19.0 s** | 49.8 s | 768 MB | **0.8×** |
| mocha-calculator, command `npm test` | StrykerJS 10.2.0 | 45 | 28 | 15.3 s | 41.6 s | 960 MB | |

- **The command runner is slower by default** because mutate.net runs half the cores' worth of commands at once
  (2 here) and StrykerJS one fewer than the cores (3). With `--concurrency 3` mutate.net took 14.9 s (3 runs), about
  the same as StrykerJS.
- **Tap is level:** both tools start a Node.js process per test file for every mutant, and that is most of the time.
- **Cucumber was measured on version 12.** With Cucumber 13.3.0 StrykerJS 10.2.0 stopped in its first test run here
  ("Failed to import formatter file"), and its formatter file was empty afterwards; mutate.net runs on 13.
- **Jasmine 7** is newer than what StrykerJS's Jasmine runner asks for (below 7), but it ran.
- preview6 has none of these runners.

### TUnit (preview7)

`samples/TUnit` (TUnit 1.95.10), measured on 2026-12-22 on another 4 vCPU container (2.1 GHz Xeon) with a local build that
includes the TUnit work, so not comparable with the table above. Medians of 5 runs after a warm-up unless noted. The first
three rows are a copy of the sample without its `[Explicit]` tests, which preview6 cannot run.

| Project | Tool | Mutants tested | Killed or timed out | Wall time | CPU time | Peak memory | vs Stryker.NET |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| TUnit/Orders (14 tests) | **mutate.net, this branch** | 41 | 37 | **8.3 s** | 18.9 s | 835 MB | **1.4×** |
| TUnit/Orders | mutate.net 1.0.0-preview6 | 41 | 37 | 8.9 s | 20.0 s | 886 MB | 1.3× |
| TUnit/Orders | Stryker.NET 5.2.0, MTP runner | 29 | 25 | 11.5 s | 15.7 s | 389 MB | |
| TUnit/Orders with its `[Explicit]` tests | **mutate.net, this branch** (1 run) | 41 | 37 | **8.4 s** | 18.5 s | 841 MB | **1.4×** |
| TUnit/Orders with its `[Explicit]` tests | mutate.net 1.0.0-preview6 | stops: "Tests fail without any mutant active" | | failed | | | |
| TUnit/Orders with its `[Explicit]` tests | Stryker.NET 5.2.0, MTP runner (1 run) | 31 | 26 | 11.5 s | 15.3 s | 394 MB | |

- **mutate.net leaves `[Explicit]` tests out**, as a normal TUnit run does. Stryker.NET tested two more mutants when the
  sample had them.
- **The same work took 40 ms off every test request on Linux.** It shortens runs with a fixed `--concurrency` (Mutate.Core at
  4 hosts: 54.5 s, before 71.9 s), not the default runs in the table above. See
  [performance.md](performance.md#delayed-acknowledgements-on-linux).
- stryker-netx, Walker, StrykerRunner and Faultify drive VSTest only, and TUnit runs on Microsoft.Testing.Platform only,
  so they cannot run these projects. FrameShift was not tried.

#### Blazor with bUnit (preview7)

`samples/Blazor`, 7 bUnit tests, on a 4-vCPU container like the one above, 2026-12-22; medians of 5 runs after a warm-up, each from
a clean checkout, with a local build that adds Blazor support.

| Tool | Mutants | Of them in `.razor` files | Tested | Killed | Wall time | CPU time | Peak memory |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| mutate.net, preview7 with Blazor support | 146 | 100 | 138 | 88 | 17.3 s | 37.9 s | 1.46 GB |
| mutate.net 1.0.0-preview6 | 46 | 0 | 40 | 25 | 16.2 s | 35.6 s | 1.27 GB |
| Stryker.NET 5.2.0, MTP runner | 40 | 0 | 30 | 19 | 23.4 s | 42.0 s | 1.00 GB |

mutate.net is 1.4× faster than Stryker.NET here while testing 4.6 times as many mutants. Stryker.NET 5.2.0 made no mutants in
`.razor` files, so an untested button or a missing parameter in one does not show in its report.

### C#, preview3 and preview5

| Project | Tool | Mutants | Killed | Wall time | CPU time | Peak memory | Processes |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator | **mutate.net 1.0.0-preview3** | 29 | 15 | **6.9 s** | 8.7 s | 419 MB | 7 |
| Calculator, with `Power` added in preview5 | mutate.net 1.0.0-preview5 | 41 | 22 | 7.9 s | 10.4 s | 440 MB | 6 |
| Calculator | Stryker.NET 5.2.0, MTP runner | 26 (14 tested) | 9 | 11.1 s | 13.3 s | 369 MB | 14 |
| Calculator | Walker 0.1.0-preview.3 | 5 | 2 | 13.7 s | 15.2 s | 512 MB | 31 |
| Calculator | Stryker.NET 5.2.0, VSTest runner | 26 (14 tested) | 9 | 14.3 s | 21.7 s | 560 MB | 23 |
| Calculator | StrykerRunner 1.2.0 (runs Stryker.NET 5.2.0) | 26 (14 tested) | 9 | 15.6 s | 24.2 s | 641 MB | 26 |
| Calculator | stryker-netx 3.3.13 | 26 (15 tested) | 8 | 25.2 s | 35.5 s | 833 MB | 19 |
| Calculator | FrameShift 0.29.168, with its build | 45 | 28 | 25.4 s | 36.2 s | 299 MB | 47 |
| Mutate.Core | **mutate.net 1.0.0-preview5** | 657 | 312 | **24.3 s** | 33.6 s | 723 MB | 7 |
| Mutate.Core | mutate.net 1.0.0-preview3 | 611 | 281 | 25.7 s | 44.5 s | 2.23 GB | 7 |
| Mutate.Core | Stryker.NET 5.2.0, MTP runner | 592 (459 scored) | 173 | 53.1 s | 87.0 s | 4.71 GB | 16 |
| Mutate.Core | Walker 0.1.0-preview.3 (one run) | 105 | 46 | 315.5 s | 404.9 s | 676 MB | 621 |
| Mutate.Core | FrameShift 0.29.168 | 746, none built | 0 | failed | | | |
| Mutate.Core | stryker-netx 3.3.13 | | | failed | | | |

- Stryker.NET counts mutants that it never tests. On Mutate.Core it created 592, marked 61 as compile errors and
  72 as ignored ("block already covered"), and scored 459. mutate.net scored all 611 that it created.
- FrameShift spent about 0.5 s per mutant (one recompile and one test host per mutant, mostly one at a time).
  Walker spent about 2.7 s per mutant (a full `dotnet build` for each).
- **preview5:** on Mutate.Core at the same commit, preview5 makes 657 mutants (the new C# mutators) and still
  finishes faster than preview3, with a third of the memory, since test sandboxes are now hard links: 2.2× faster
  than Stryker.NET. The Calculator sample gained a `Power` method with an endless-loop mutant for the hit limit, so
  its preview5 row is not the same project as the others.
- With 4 cores, the gap to Stryker.NET on Mutate.Core (2.1×) is smaller than on the 8-core machine (2.7×).

### Large solution (preview6)

`bench/enterprise/Bank` is a generated banking-style solution (Domain, Application and Infrastructure projects, 147
files, 8.2k lines, 368 xUnit v3 tests with shared fixtures, theories, simulated I/O latency and end-to-end tests),
built to reproduce a user's report that preview5 was only 1.0 to 1.5× faster than Stryker.NET on a real enterprise
solution. Release build, no result cache, 4 shared cores, median of 3 runs (Stryker.NET: 2 runs).

| Project | Tool | Mutants tested | Wall time | vs Stryker.NET |
| --- | --- | ---: | ---: | ---: |
| Bank | **mutate.net 1.0.0-preview6** (6 hosts picked automatically, test stages) | 3,236 | **196.9 s** | 5.1× |
| Bank | mutate.net before preview6 (2 hosts, one request per mutant) | 3,236 | 605.8 s | 1.6× |
| Bank | Stryker.NET 5.2.0, MTP runner, `--mutation-level Complete` | 2,411 | 995.5 s | |
| Mutate.Core (current code) | **mutate.net 1.0.0-preview6** (7 hosts) | 1,793 | **41.0 s** | 4.7× |
| Mutate.Core (current code) | mutate.net before preview6 | 1,793 | 74.9 s | 2.6× |
| Mutate.Core (current code) | Stryker.NET 5.2.0, MTP runner | 1,281 | 194.1 s | |
| Calculator | mutate.net 1.0.0-preview6 | 30 | 7.3 s | 2.1× |

- The mutant phase was 97% of the Bank run. Its test hosts mostly wait on I/O, so the old default of half the cores
  left the machine idle; and a mutant killed by a 1 ms unit test still waited for the 50 to 400 ms end-to-end tests
  the framework had already started. See [performance.md](performance.md#enterprise-solutions).
- The Mutate.Core rows are the code at the time of preview6, which has grown since the rows above, so they are not
  comparable with them.

### JavaScript/TypeScript, preview3 and preview5

| Sample | Tool | Mutants | Killed | Timeouts | Wall time | CPU time | Peak memory | Processes |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Vitest | **mutate.net 1.0.0-preview5**, Rust engine | 46 | 28 | 2 | **4.8 s** | 9.2 s | 507 MB | 44 |
| Vitest | mutate.net, Rust engine | 46 | 28 | 2 | 9.0 s | 17.7 s | 640 MB | 46 |
| Vitest | mutate.net, Babel engine | 46 | 28 | 2 | 9.0 s | 17.8 s | 643 MB | 45 |
| Vitest | StrykerJS 10.2.0 | 45 | 28 | 1 | 4.1 s | 10.0 s | 838 MB | 9 |
| Jest | **mutate.net 1.0.0-preview5**, Rust engine | 46 | 28 | 2 | **4.4 s** | 9.4 s | 645 MB | 6 |
| Jest | mutate.net, Rust engine | 46 | 28 | 2 | 10.3 s | 22.7 s | 1.03 GB | 6 |
| Jest | mutate.net, Babel engine | 46 | 28 | 2 | 10.5 s | 23.7 s | 1.02 GB | 6 |
| Jest | StrykerJS 10.2.0 | 45 | 28 | 1 | 8.1 s | 21.4 s | 1.85 GB | 10 |

- **preview5 closes the gap.** With the hit limit, the two endless-loop mutants end as timeouts at once: the
  mutant phase on Vitest took 3.8 s instead of 8.2 s. mutate.net is now 1.2× slower than StrykerJS on Vitest
  (4.8 s against 4.1 s) and 1.8× faster on Jest (4.4 s against 8.1 s). The rows without a version are preview3.
- **Why preview3 was slower here.** Two mutants make the loop on line 36 of `calc.ts` endless (its condition to
  `true`, and `i++` to `i--`). mutate.net lets each run until the 5 s timeout: its `mutants` phase took 8.2 s while
  the tool itself used 0.6 s of CPU. With `--timeout-ms 1000` the whole Vitest run took 5.7 s. StrykerJS injects a
  hit counter into the instrumented code (`hitLimit`) and stops a test as soon as a mutant runs far more often than
  in the dry run, so it reports the endless loop as a timeout almost at once.
- On the 8-core machine in [benchmarks.md](benchmarks.md) the order was the other way round (mutate.net 8.0 s
  against StrykerJS 8.9 s on Vitest, 9.5 s against 13.9 s on Jest). With 4 cores, fewer workers share the 5 s
  timeouts, so they weigh more.

## The tools

### Mutation engines

| Tool | Version, release | What it is | How it runs mutants | Test runners | Result here |
| --- | --- | --- | --- | --- | --- |
| **mutate.net** (`dotnet-mutate`) | 1.0.0-preview7 (local build; preview6 is the published one), Dec 2026 | Fast mutation testing for C#, F#, JS/TS, Rust, Go and Python | Mutant schemata: all mutants in one build, switched at run time; per-test coverage; warm test hosts; result cache | MTP, VSTest (preview7); Vitest, Jest, and from preview7 Mocha, Jasmine, Karma, Cucumber, Tap, command; cargo, go test, pytest | Ran on everything |
| **Stryker.NET** (`dotnet-stryker`) | 5.2.0, Nov 2026 | The reference .NET tool | Mutant schemata, per-test coverage, mutation levels, since/baseline incremental | VSTest, MTP | Ran on both C# projects |
| **StrykerJS** (`@stryker-mutator/core`) | 10.2.0 | The reference JS/TS tool | Mutant schemata, per-test coverage, hit limit for endless loops, static-mutant detection, checker plugins (TypeScript) to drop invalid mutants, incremental mode | Vitest, Jest, Mocha, Karma, Jasmine, Cucumber, Tap, command | Ran on every JS sample (Cucumber 12, not 13) |
| **stryker-netx** (`dotnet-stryker-netx`) | 3.3.13, Jun 2026 | Community fork of Stryker.NET 4.14.1 for .NET 10 with `.slnx` support | Schemata; 26/43/50 mutators by `--mutation-profile`; 5 equivalent-mutant filters | VSTest only; test projects net8.0 to net10.0 | Calculator ran; Mutate.Core failed |
| **FrameShift** (`NetEvolve.FrameShift.Execution`) | 0.29.168, Oct 2026 | Execution check for the FrameShift analyzer | Recompiles the given source files once per mutant against a built test output and reads the test host's exit code | Any (runs the test host) | Calculator ran with a workaround; Mutate.Core failed |
| **Walker** (`Walker.Cli`) | 0.1.0-preview.3, Oct 2026 | Diff-aware mutation testing for CI and AI agents | One `dotnet build` per mutant of the changed lines; mutant and time budgets; isolated worktree; JSON for agents | VSTest only | Ran on both, with 6 operators |
| **Faultify** | 0.2.0, Feb 2021 | IL-level mutation testing | Rewrites compiled IL with Mono.Cecil | VSTest | Crashes on Linux (named memory maps are Windows-only) |
| **Sabota** | 0.5.2, Dec 2026 | Mutation testing for F# | FSharp.Compiler.Service AST, source-text mutation, a rebuild per category batch | dotnet test | Not run: the samples are C# |

`faultify.cli` 0.0.2 is an earlier package of the same Faultify CLI.

### Wrappers, companions and other tools

| Tool | Version, release | What it is | Result here |
| --- | --- | --- | --- |
| **StrykerRunner** | 1.2.0, May 2026 | Runs the installed Stryker.NET once per source project of a solution and merges the JSON reports into one HTML report. Cannot pass Stryker options, so VSTest only. | Ran after changing a `..\` ProjectReference to `../`, which it cannot read on Linux. About 1.3 s over Stryker.NET alone. |
| **stryker-agent** (asked for as "stryket-agent") | 0.1.2, Jan 2026 | Answers questions about a Stryker.NET report for AI agents: summary, files, mutants, one mutant, export to JSONL or SQLite. Runs nothing. | Works. Its score counts compile errors in the denominator: 33.3% on Mutate.Core where Stryker.NET reports 37.9%. |
| **Penghou mutation harness** (`mh`) | 0.1.0-preview.6, Dec 2026 | Orchestration and evidence layer over Stryker.NET 4.2.0, StrykerJS and cargo-mutants: campaign plans, activation checks, count reconciliation, SHA-256 evidence seals. No mutators. | Not run: it needs a campaign config, and its Stryker.NET adapter is qualified on Windows only. |
| **JitTest** | 1.0.1, Feb 2026 | Asks an LLM (Ollama or GitHub Models) to guess the intent of a git diff, invent a few realistic mutants and write throw-away tests that catch them. A test generator, not a mutation score. | Not run: no LLM endpoint here. |

### Features side by side

| Feature | mutate.net | Stryker.NET 5.2 | StrykerJS 10.2 | stryker-netx | FrameShift | Walker |
| --- | --- | --- | --- | --- | --- | --- |
| Mutant schemata (one build) | Yes | Yes | Yes | Yes | No | No (experimental switch mode) |
| Per-test coverage | Yes | Yes | Yes | Yes | No | Coverage-based test choice |
| Endless-loop detection | Hit limit, every language (preview5) | Timeout only | Hit limit | Timeout only | Timeout only | Timeout only |
| Microsoft.Testing.Platform | Yes | Yes | n/a | No | Yes | No |
| VSTest | Yes (preview7) | Yes | n/a | Yes | Yes | Yes |
| .NET 11 projects | Yes | Yes | n/a | No | Yes | Yes |
| Incremental runs | Result cache, `--since`, portable incremental file (preview5) | `--since`, baseline | Incremental file | `--since`, baseline | No | Git diff only |
| Score thresholds, failing exit code | Yes (preview5), shown in every report | Yes | Yes | Yes | No (by design) | Exit codes 0 to 3 |
| Mutant or time budget | `--max-mutants`, `--time-budget` (preview6) | No | No | No | Per-mutant timeout | `--max-mutants`, total budget |
| Solution-wide run | `--solution`, `--project-filter` (preview5) | `--solution` | n/a | `--solution`, `--all-projects` | No | No |
| Equivalent-mutant filters | 11 filters, compile check per mutant (preview6) | Compile check | Checker plugins | 5 filters | Build check | No |
| Reports | JSON, HTML, Markdown, Stryker schema, own dashboard (preview5), GitHub job summary, JSON summary on stdout (preview6), TOON, PDF (preview7) | JSON, HTML, dashboard | JSON, HTML, dashboard, and more | JSON, HTML, dashboard | Console, HTML, Markdown, GitHub summary | Text, JSON |
| Report format | Own JSON schema, and mutation-testing-report-schema (preview5) | mutation-testing-report-schema | mutation-testing-report-schema | mutation-testing-report-schema | Own | Own |
| Languages | C#, F# (preview6), JS/TS, Rust, Go, Python | C# | JS/TS | C# | C# | C# |
| Test filter | `--test-filter`, `dotnet test --filter` syntax (preview5) | `--test-case-filter` | n/a | `--test-case-filter` | No | No |
| Dashboard | Own, self-hosted, with badges and history (preview5); as a Windows, systemd or launchd service or a container (preview7) | Stryker dashboard service | Stryker dashboard service | Stryker dashboard service | No | No |
| Source-generated code | IL mutation, `--il generated` (preview5) | No | n/a | No | No | No |
| Mutation levels or profiles | Profiles `default`/`strong`/`all` and Stryker's levels (preview6) | Levels | n/a | Levels and profiles | No | No |
| Static mutants | Flagged, fresh process, `--ignore-static` (preview6) | No | `ignoreStatic` | No | No | No |
| Kill confirmation (flaky tests) | `--confirm-kills` (preview7) | No | No | No | No | `--confirm-kills` |
| Suggested tests for survivors | `report suggest-tests`, opt-in LLM (preview7) | No | No | No | No | No |
| FsCheck and CsCheck tests | Fixed inputs, 17 mutators for each kind of test (preview7) | Runs them with random inputs; verdicts change between runs | n/a | Not checked | Not checked | Not checked |
| Architecture tests (NetArchTest, ArchUnitNET) | Found on their own, 13 `arch.*` mutators, run on the original assembly (preview7) | No mutators for them | n/a | No mutators for them | No mutators for them | No mutators for them |
| Blazor `.razor` files | C# and markup, 17 `blazor.*` mutators, tested with bUnit (preview7) | No (`.cs` and code-behind only) | n/a | Not tried | Not tried | Not tried |
| TypeScript type check | `--ts-checker` (preview6) | n/a | Checker plugin | n/a | n/a | n/a |
| Phase timings | `--timings` (preview6) | No | No | No | No | No |
| Install | .NET tool; also winget, apt, Homebrew and npm packages with a choice of languages (preview7, built but not published yet) | .NET tool | npm | .NET tool | .NET tool | .NET tool |
| TUnit projects | Yes; `[Explicit]` tests left out (preview7) | Yes, with `--test-runner mtp` | n/a | No (VSTest only) | Not tried | No (VSTest only) |

## Mutators

| Tool | Mutators | What they cover |
| --- | --- | --- |
| mutate.net, C# | 227 ids in 20 groups by default (preview5; 140 in preview3), 268 with `--mutator-profile all` (preview6), plus 37 `il.*` with `--il`, plus 13 `arch.*` for architecture tests (preview7; 6 by default) | arith, rel, eq, logic, bool, unary, bit, assign, conditional, null, checked, string (25), math (51), linq (43), regex (14), pattern (12), initializer, statement, block, async (ConfigureAwait); the IL set covers arithmetic, comparisons, branches, bitwise and constants in compiled code |
| mutate.net, C#, FsCheck and CsCheck tests | 17 `property.*` ids (preview7), on when such tests are found | algebra (3), stateful (2), metamorphic, specification, parallel (3), equality (3), regression (3), performance |
| Stryker.NET 5.2.0 | 26 | Binary expression, boolean, negate condition, conditional, assignment, prefix and postfix unary, checked, string, string empty, string method, string method to constant, interpolated string, LINQ, math, collection expression, array creation, initializer, object creation, block, statement, null coalescing, regex, is-pattern, relational and binary patterns |
| stryker-netx 3.3.13 | 26 default, 43 Stronger, 50 All | The Stryker.NET 4.14.1 set, plus operator deletion, inline constants, constant replacement, full relational matrix, type-driven return, constructor null, naked receiver, argument propagation, match guard, switch arm deletion, `with` expression, member variable, method body replacement, async/await, ConfigureAwait, WhenAll to WhenAny, DateTime, Span/Memory, exception swap, unary operator insertion |
| FrameShift 0.29.168 | 38 | Arithmetic, relational, equality, logical and bitwise operators and assignments, increment and decrement, unary, negation, boolean, numeric, string and nullable literals, conditional, null coalescing, checked context, parenthesization, statement removal, optional argument removal, collection initializer, LINQ, Math, string methods, case conversion, `CultureInfo`, format provider, `StringComparer` and `StringComparison`, 10 regex mutators |
| Walker 0.1.0-preview.3 | 6 | Conditional boundary, equality, null handling, boolean logic, return value, arithmetic, plus custom faults from a manifest |
| Faultify 0.2.0 | 9 analyzers | Arithmetic, comparison, logical and bitwise opcodes, boolean branches, boolean, number and string constants, arrays, variables, all on IL |
| mutate.net, Blazor | 13 more ids by default, 4 more with `strong` (preview7) | Event handlers and modifiers, `@bind`, component parameters, child content, `@ref`, output, dynamic attributes, `EventCallback`, `StateHasChanged`, `ShouldRender`; opt-in: static markup and attributes, `@key`, `@rendermode` |
| mutate.net, F# | 185 ids by default (preview7; 30 in preview6), 223 with `--mutator-profile all` | The C# set where F# has the syntax: arith, rel, eq, logic, bit, unary, conditional, bool, null (options), pattern, string (25), math (51), linq (43, the `List`, `Seq`, `Array` and `Set` functions included), regex (14), number, collection, statement, block, checked, async (ConfigureAwait) |
| Sabota 0.5.2 (F#) | 9 categories | Arithmetic, boolean, conditional, control flow, equality, option, relational boundary and reversal, return list value, plus custom union-case swaps |
| mutate.net, JS/TS | 72 ids in 19 groups (preview5; 58 before) | arith, rel, eq, logic, bool, unary, update, bit, assign, cond, string, array, object, optional, method, statement, block, arrow, regex (14) |
| StrykerJS 10.2.0 | 18 | Arithmetic, array declaration, arrow function, assignment, bitwise, block statement, boolean literal, conditional expression, empty expression, equality, logical, method expression, object literal, optional chaining, regex, string literal, unary, update |

Mutants each tool made on the Calculator sample: stryker-netx with `--mutation-profile All` 177 (27 of them
compile errors, 14 timeouts), FrameShift 45, mutate.net 29, Stryker.NET 26, stryker-netx by default 26, Walker 5.

## What failed, and why

- **FrameShift on Mutate.Core:** all 746 mutants failed to build. It compiles the files it is given without
  running source generators, so the System.Text.Json contexts in `MutationReport.cs` and `ResultCache.cs` have no
  generated half (CS0534).
- **stryker-netx on Mutate.Core:** "Internal error due to compile error". Its workspace did not resolve the
  System.IO.Hashing package, so `XxHash128` was missing before any mutation was placed.
- **stryker-netx and Walker on MTP projects:** neither can run Microsoft.Testing.Platform test projects, which is
  what both samples and the xUnit v3 templates use. Walker passes `--logger trx`, which MTP rejects.
- **Walker `--isolate` on Mutate.Core:** "Unevaluated build expressions cannot be isolated", because of the
  repository's `Directory.Build.props`. It ran without isolation.
- **StrykerRunner on Linux:** found no source project until the test project's `ProjectReference` used `/`.
- **Faultify:** `PlatformNotSupportedException: Named maps are not supported`. It targets .NET Core 3.1.

## What mutate.net could adopt

Ranked by value for mutate.net's users against the work it takes. Effort is S (a day or less), M (a few days)
or L (a week or more). The Status column says where each one went in [the release plan](release-plan.md).

| Rank | Idea | From | Value | Effort | Status |
| ---: | --- | --- | --- | --- | --- |
| 1 | **Hit limit for endless loops.** Count how often each mutant's switch runs during a test, compare with the dry run, and end the test once a mutant runs, say, 100× more, reporting a timeout at once. Cuts the 5 s wait per endless loop that made mutate.net slower than StrykerJS here. The runtime switches in every language module could count hits. | StrykerJS (`hitLimit`) | High | M | Done in preview5 |
| 2 | **Score thresholds and a failing exit code.** `thresholds: { high, low, break }` and `--break-at`, so CI fails below a score. The Stryker config migration drops these today. | Stryker.NET, StrykerJS, Walker | High | S | Done in preview5 |
| 3 | **Write the mutation-testing-report-schema JSON** as another reporter. Opens the Stryker dashboard, the mutation-testing-elements HTML report, stryker-agent, StrykerRunner merging and Penghou to mutate.net reports with no extra work. | Stryker.NET, StrykerJS, stryker-agent | High | S | Done in preview5 |
| 4 | **Regex mutators for JavaScript/TypeScript.** The C# side has 14 `regex.*` mutators; regex literals and `new RegExp("...")` in JS get none. The README says the JS set covers StrykerJS, which has a regex mutator. | StrykerJS | High | S to M | Done in preview5 |
| 5 | **Solution-wide runs.** `--solution app.slnx` mutates every non-test project, finds each one's tests, shares test hosts, and writes one merged report. | Stryker.NET, stryker-netx, StrykerRunner | High | M | Done in preview5 |
| 6 | **Agent- and CI-friendly output.** A short JSON summary on stdout (`--format json`), stable exit codes (passed, survivors, infrastructure error, incomplete), a GitHub Actions job-summary reporter, and query commands over a report (`dotnet mutate report survivors`, `mutant <id>`). | Walker, FrameShift, stryker-agent | Medium | S to M | Done in preview6 |
| 7 | **Mutant and time budgets.** `--max-mutants` and `--time-budget`, picking mutants spread across files, and reporting the run as incomplete when the budget ends. Useful for pull-request checks next to `--since`. | Walker | Medium | S | Done in preview6 |
| 8 | **Ignore or flag static mutants** (mutants in initializers that every test reaches once and that need a fresh process). | StrykerJS (`ignoreStatic`) | Medium | S | Done in preview6 |
| 9 | **Equivalent-mutant filters.** Skip mutants that cannot change behaviour, such as `x * 1`, `x / 1`, `!!b`, a boundary change on a value that is always an exact match, and mutants Roslyn's semantic model proves identical. Raises the score's meaning and saves test time. | stryker-netx | Medium | M | Done in preview6 |
| 10 | **Opt-in stronger mutators behind a profile.** For example `--mutators stronger`: constant replacement, the full relational matrix, switch-arm deletion, `with`-expression removal, `DateTime` add sign, `StringComparison`/`CultureInfo`/format-provider arguments, optional-argument removal, type-driven return values, exception swap. | stryker-netx, FrameShift | Medium | M | Done in preview6 |
| 11 | **TypeScript checker for JS/TS.** Type-check each mutant and report the ones that cannot compile as compile errors instead of counting them as killed. | StrykerJS checker plugins | Medium | M | Done in preview6 |
| 12 | **Kill confirmation.** Rerun the failing tests of a killed mutant on the original code to catch flaky tests that would inflate the score. | Walker (`--confirm-kills`) | Low to medium | S | Done in preview7 (not published yet) |
| 13 | **F# support** as another language module. | Sabota | Medium for F# teams | L | Done in preview6; as many mutators as C# where F# has the syntax in preview7 |
| 14 | **Suggest a test for a survivor** with an LLM, as an opt-in step after the run. | JitTest | Low to medium | L | Done in preview7 (not published yet) |

Not worth adopting: a recompile or `dotnet build` per mutant (FrameShift, Walker) is what makes them 10 to 50×
slower per mutant than schemata; IL-level mutation (Faultify) cannot show the mutant as source and breaks on
newer compilers (mutate.net's own IL mutation, added in preview5, is limited to code with no source, such as generator output, and maps each mutant to its file and line through the PDB); evidence sealing (Penghou) serves audits more than developers.
