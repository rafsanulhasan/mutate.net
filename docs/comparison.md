# mutate.net next to other mutation testing tools

How mutate.net compares with the other mutation testing tools for .NET on NuGet, and with StrykerJS for
JavaScript/TypeScript: what each tool is, which mutators it has, how fast it runs on the same projects, and what
mutate.net could take from each. Measured on 2026-12-21 with dotnet-mutate 1.0.0-preview3; mutate.net was measured
again with 1.0.0-preview5 on the same machine (rows marked preview5), and with 1.0.0-preview6 on a large
banking-style solution (2026-12-22, rows marked preview6). On 2026-12-22 a build of 1.0.0-preview7
was measured next to preview6, Stryker.NET 5.2.0 and StrykerJS 10.2.0 on one machine
([preview7](#preview7)). On 2027-01-01 and 02 the two samples were measured in every language with preview9, next to cargo-mutants, Gremlins and
mutmut too, Java, C, C++ and PHP next to PIT, Mull and Infection, and the C# and F# ones next to Mutato 0.9.15. On 2026-12-26 mutate.net,
Stryker.NET and Mutato ran [on mutate.net's own code](#three-tools-on-mutatenets-own-code). The sample runs: [those are the current numbers](#the-bank-and-the-calculator-current-numbers). The feature table shows what each preview added.

## Summary

- **Next to Mutato, a new C# and F# tool, mutate.net takes about the same time on the Bank with all tests,** 0.96× its speed in C# and 1.03× in F#, with 58 to 81% more mutants. On the Calculator it has 0.81 to 0.95×.
  Mutato is clearly faster on the Bank's unit tests alone: 38.1 s against 47.8 s in C#, 59.0 s against 91.4 s in F#. See [next to Mutato](#next-to-mutato-a-new-c-and-f-tool).
- **On mutate.net's own code Mutato was faster on every project:** 180 minutes against 457 for mutate.net and 981 for Stryker.NET on the 16 projects that all three
  could test, with about half as many mutants as mutate.net. mutate.net and Mutato left 0.5% and 0.6% of their mutants, Stryker.NET 10.8%. mutate.net's times are from
  before its newest speed change. See [three tools on mutate.net's own code](#three-tools-on-mutatenets-own-code).
- **On the two samples it is faster than Stryker.NET, StrykerJS, cargo-mutants, Gremlins, mutmut and Infection:** 9.3× and 7.6× Stryker.NET's speed on the Calculator and the Bank, 1.1× on both that of StrykerJS on Vitest (0.7× and 0.8× with preview8),
  8.7× and 15.1× cargo-mutants, 6.5× and 2.9× Gremlins (which needs a memory limit to finish the Bank), 3.2× and 1.3× mutmut, 1.7× and 2.4× Infection.
  These are the tools' defaults. With 4 processes for every tool mutate.net has 6.6× and 2.7× Stryker.NET's speed.
- **Java, C, C++ and PHP are experimental.** mutate.net is level with PIT on the Calculator (1.0×) and 2.0× as fast on the Bank. Mull is faster on the Calculator in C and C++ (mutate.net has 0.3× and 0.5× its speed, with over
  twice as many mutants). On the Bank mutate.net has 13.7× Mull's speed in C and 1.7× in C++.
- **mutate.net's own tests kill 99.3% of the mutants of its whole solution:** 24,109 of 24,279 in 12 projects with
  preview7, and 99.5% (40,509 of 40,726 in 20 projects) with the code of preview8 ([self-mutation.md](self-mutation.md)).
- **Stryker.NET and Mutato are the real competitors for C#.** mutate.net preview7 is 5.3× as fast as
  Stryker.NET 5.2.0 on a large banking-style project (183 s against 974 s) and
  2.0× on the small calculator in `tests/fixtures` (5.4 s against 10.9 s), with more mutants tested both times.
- **It is behind Stryker.NET where preview7 adds many mutants of a costly kind:** 0.9× on CsCheck tests (15.5 s for 107 mutants against
  14.0 s for 39). Mutants for architecture tests cost much too, about 0.26 s each on the Bank, because each needs its own process.
- **preview7 is about as fast as preview6** on the same mutants. It adds features, not speed: VSTest and TUnit support, more
  JavaScript test runners, kill confirmation, suggested tests, TOON and PDF reports, and mutators for Blazor, architecture
  tests, property-based tests and F#.
- **Of the other C# engines, two failed on mutate.net's core library** (FrameShift, stryker-netx) and Walker covered only 105
  mutants in 5 minutes. Faultify does not run on Linux and has had no release since 2021. The rest are wrappers
  around Stryker.NET, a report reader, an LLM test generator and an F#-only tool (mutate.net supports F# itself since preview6).
- **preview7 runs every test runner StrykerJS supports.** On the same small sample it is 2.3× as fast as StrykerJS 10.2.0
  on Jest, 1.5× on Mocha, 1.5× on Cucumber, 1.9× on Jasmine and 3.6× on Karma. The two are level on Vitest
  (3.09 s against 3.12 s) and Tap, and mutate.net was slower with a plain test command (16.9 s against
  13.2 s), where it ran two commands at once and StrykerJS four. Since then it adds processes when cores sit idle.
- **On the large solution preview6 was measured at 5.1× Stryker.NET** (197 s against 995 s on a generated
  banking-style solution with 368 tests and slow end-to-end tests). preview5 was only 1.6× faster there, close to
  the 1.0 to 1.5× a user measured on a real enterprise solution: too few test hosts, and kills that waited for slow
  tests. preview6 fixes both (one host per core, raised when hosts wait on I/O, and test stages).
- **FsCheck and CsCheck tests get the same generated inputs in every run** (preview7), which Stryker.NET does not do:
  on a small library where few inputs reach one branch, no verdict changed in 8 runs, against 5 of 11 with
  Stryker.NET 5.2.0 on CsCheck and 3 of 11 on FsCheck. See [performance.md](performance.md#fscheck-and-cscheck-tests).
- **mutate.net has the most C# mutators** (298 ids by default, 342 with `--mutator-profile all`, plus 37 IL
  mutators and, in preview7, 17 for Blazor, 17 for FsCheck and CsCheck tests and 13 for architecture tests,
  and since then 15 for Playwright, 14 for Razor Pages and MVC views, 5 for parallel tasks, 7 for Fluxor, 49 for Rx.NET and R3 and 7 for ReactiveUI: 449 in total,
  against Stryker.NET's 26), and supports Stryker.NET's mutation levels. [mutators.md](mutators.md) lists them by language.
  For JavaScript it has 130 ids, 13 of them for Redux and other stores and 45 for RxJS, against StrykerJS's 18 mutators, regex mutators included since preview5. The two
  numbers do not count the same thing: one StrykerJS mutator makes several kinds of change, and each kind is an id of its own here.
- **preview5 adopted the five top ideas** below (hit limit, thresholds, the Stryker report format, JS regex
  mutators, solution-wide runs) and added an own dashboard, IL mutation of generated code, a portable incremental
  file and a test filter. **preview6 adopted ideas 6 to 11 and 13**: agent and CI output, budgets, static
  mutants, equivalent-mutant filters, a stronger mutator profile, a TypeScript checker and F# support. **preview7
  adopts the last two**, 12 and 14: kill confirmation and suggested tests. It also brings the F# mutators level with C#
  (223 ids with every profile in preview7 and 284 now, against 30 in preview6 and Sabota's 9 categories).

## How it was measured

These points describe the preview3 to preview6 tables. The preview7 table has its own method above it.

- **Machine:** a cloud container with 4 vCPUs on Ubuntu 24.04, .NET SDK 11.0.101, plus the .NET 10.0.16 runtime and
  SDK 10.0.405 (stryker-netx and the VSTest tools need them), Node.js 22.23.5. This is not the machine in
  [benchmarks.md](benchmarks.md) (an 8-core i7), so the absolute numbers differ. Compare the ratios.
- **Method:** whole runs through `bench/measure_run.py`, from a clean checkout (`git clean -xfd`) so that each run
  includes its own build, median of 5 runs after one warm-up run. CPU and memory are summed over every process
  the run starts.
- **Mutate.Core is one project of mutate.net,** its core library. Its rows below time the tools on that project alone. The result
  for the whole solution is in [self-mutation.md](self-mutation.md), and that of Stryker.NET and Mutato [below](#three-tools-on-mutatenets-own-code).
- **Projects:** `tests/fixtures/Calculator` (2 files, 48 lines, 6 tests), `src/Mutate.Core` with `tests/Mutate.Core.Tests`
  (14 files, 1,352 lines, 30 tests) at commit c02987b, and `tests/fixtures/js-calculator` (Vitest) and
  `tests/fixtures/jest-calculator` (Jest), 41 lines and 7 tests each.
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

### The Bank and the Calculator (current numbers)

The two [samples](../samples/README.md) with their unit and integration tests, measured on 2027-01-01 and 02 with a Release build of the final preview9 code,
all on one cloud container (4 vCPUs, 15 GB). Every time is the median of three to seven runs, and the tools took turns. Other containers are faster or slower, so compare times only within this table.
Mutants is killed + survived + not covered, and the score is killed ÷ mutants. For every tool a timeout and a hit limit count as killed, which is [the rule since preview9](loop-detection.md#the-second-look-killed-survived-or-unconfirmed);
compile errors and runtime errors are left out. Core time per mutant is wall time × 4 cores ÷ the mutants that ran.

| Sample | Other tool | mutate.net | Other tool's time | Speed | Mutants, mutate.net | Other tool | Score, mutate.net | Other tool | Core time per mutant, mutate.net | Other tool |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator, C# | Stryker.NET 5.2.0 | 28.6 s | 4 min 27 s | **9.3×** | 604 | 371 | 98.2% | 97.6% | 189 ms | 2,878 ms |
| Calculator, C# | Mutato 0.9.15 | 28.6 s | 23.2 s | **0.8×** | 604 | 348 | 98.2% | 96.8% | 189 ms | 267 ms |
| Calculator, F# | Mutato 0.9.15 | 33.7 s | 32.0 s | **0.9×** | 508 | 302 | 96.5% | 94.7% | 266 ms | 424 ms |
| Calculator, TypeScript | StrykerJS 10.2.0 | 41.7 s | 46.4 s | **1.1×** | 721 | 654 | 96.0% | 95.3% | 232 ms | 284 ms |
| Calculator, Rust | cargo-mutants 27.1.0 | 17.1 s | 2 min 29 s | **8.7×** | 396 | 386 | 97.0% | 96.9% | 173 ms | 1,548 ms |
| Calculator, Go | Gremlins 0.9.2 | 4.3 s | 27.9 s | **6.5×** | 232 | 227 | 96.1% | 96.0% | 74 ms | 492 ms |
| Calculator, Python | mutmut 3.10.0 | 20.8 s | 66.0 s | **3.2×** | 806 | 755 | 95.0% | 95.0% | 104 ms | 350 ms |
| Calculator, Java | PIT 1.24.0 | 23.0 s | 23.6 s | **1.0×** | 313 | 268 | 97.1% | 97.0% | 293 ms | 353 ms |
| Calculator, C | Mull 0.40.0 | 3.7 s | 1.3 s | **0.3×** | 457 | 214 | 92.1% | 91.6% | 33 ms | 24 ms |
| Calculator, C++ | Mull 0.40.0 | 37.1 s | 17.4 s | **0.5×** | 385 | 165 | 93.2% | 88.5% | 386 ms | 422 ms |
| Calculator, PHP | Infection 0.35.16 | 11.5 s | 19.0 s | **1.7×** | 613 | 509 | 94.6% | 95.1% | 75 ms | 149 ms |
| Bank, C# | Stryker.NET 5.2.0 | 4 min 14 s | 32 min 6 s | **7.6×** | 4,652 | 3,164 | 79.8% | 76.4% | 224 ms | 2,524 ms |
| Bank, C# | Mutato 0.9.15 | 4 min 14 s | 4 min 4 s | **1.0×** | 4,652 | 2,564 | 79.8% | 80.0% | 224 ms | 393 ms |
| Bank, F# | Mutato 0.9.15 | 2 min 38 s | 2 min 42 s | **1.0×** | 3,735 | 2,370 | 79.8% | 75.0% | 175 ms | 283 ms |
| Bank, TypeScript React module | StrykerJS 10.2.0 | 2 min 41 s | 3 min 3 s | **1.1×** | 448 | 368 | 86.2% | 88.6% | 1,453 ms | 2,012 ms |
| Bank, Rust | cargo-mutants 27.1.0 | 71.6 s | 18 min 5 s | **15.1×** | 2,204 | 2,017 | 79.8% | 80.7% | 135 ms | 2,152 ms |
| Bank, Go | Gremlins 0.9.2 | 61.5 s | 2 min 58 s | **2.9×** | 1,692 | 1,648 | 80.1% | 67.4% | 149 ms | 487 ms |
| Bank, Python | mutmut 3.10.0 | 4 min 28 s | 5 min 59 s | **1.3×** | 9,176 | 8,247 | 84.9% | 85.5% | 119 ms | 176 ms |
| Bank, Java | PIT 1.24.0 | 84.0 s | 2 min 50 s | **2.0×** | 2,350 | 1,975 | 82.9% | 84.6% | 150 ms | 361 ms |
| Bank, C | Mull 0.40.0 | 60.3 s | 13 min 46 s | **13.7×** | 3,474 | 1,739 | 78.3% | 80.2% | 74 ms | 1,900 ms |
| Bank, C++ | Mull 0.40.0 | 5 min 29 s | 9 min 5 s | **1.7×** | 2,511 | 689 | 80.2% | 82.9% | 552 ms | 3,163 ms |
| Bank, PHP | Infection 0.35.16 | 1 min 49 s | 4 min 16 s | **2.4×** | 4,760 | 3,836 | 78.2% | 81.0% | 95 ms | 267 ms |

cargo-mutants reports no uncovered mutants: they count as survived there. Mull and Infection leave out mutants on lines that no test
reaches, so their mutants and scores are about tested code only. Counted that way, mutate.net scores 82.9% on the Bank in C, 84.3% in C++ and 81.4% in PHP. Gremlins ran the Bank with `--test-memory-limit 1G`.

mutate.net is faster than the established tool of each language here, except Mull on the C and C++ Calculator. It is level with PIT on the Java Calculator and with Mutato on the Bank, and a little slower than Mutato on the Calculator.
Killed and survived counts, ranges, CPU, memory, F#, Angular, Blazor and every test framework are in
[benchmarks.md](benchmarks.md#the-two-samples-in-every-language).

#### Why the Bank's score is 80% here and 76% with Stryker.NET

Compared mutant by mutant on the whole C# Bank with all tests (Stryker.NET 5.2.0 on Microsoft.Testing.Platform, and the final code of preview9):
79.8% of 4,652 mutants against 76.4% of 3,164.

| Mutants | Number | Score, mutate.net | Score, Stryker.NET |
| --- | ---: | ---: | ---: |
| Tested by both tools | 2,956 | 73.6% | 75.7% |
| Tested by mutate.net, left out by Stryker.NET (158 of them "removed by block already covered") | 168 | 91.1% | |
| Only made by mutate.net | 1,528 | 90.5% | |
| Only made by Stryker.NET | 208 | | 86.1% |

- **The same mutant gets the same verdict in 2,870 of 2,956 cases. We made 85 of the other 86 changes by hand, and mutate.net was right each time.**
  - 74 are killed for Stryker.NET and survive here. With these changes made by hand, every test that the tools ran still passes. Stryker.NET names tests of the web
    pages in `Bank.BackOffice.Tests` for nearly all of them. One example is an emptied `"SEK"` in the list of currencies, which fails the search for a customer's name there.
  - 11 in the pages of `Bank.BackOffice` are killed here and "not covered" for Stryker.NET. Made by hand one at a time, each of them fails a test.
  - The last one turns `ConfigureAwait(false)` into `true`. mutate.net makes sure that the code then really resumes on the caller's context, so a test can notice it.
- **mutate.net makes 1,528 mutants that Stryker.NET does not**, and tests find most of them: 745 replace or negate a condition, 189 remove a whole block,
  146 turn `>` into `<=` or `<` into `>=`. They raise the score.
- **Stryker.NET makes 208 mutants that mutate.net leaves out by default**, 173 of them `<` to `>` and the like. They are in the `strong` profile.

So a score of one tool says nothing next to a score of the other. Compare a project with its own earlier runs.

### Next to Mutato, a new C# and F# tool

Mutato 0.9.15 from NuGet and the final preview9 code, on 2027-01-01 and 02 on the same container as the table above: medians of 3 to 7 runs, the two tools in turns. Both tools compile the
tests ahead of time; a repeat run finds that done. CPU, memory, ranges and method are in [benchmarks.md](benchmarks.md#next-to-mutato).

| Project and tests | mutate.net | Mutato | mutate.net's speed | Repeat run, mutate.net | Mutato | mutate.net's speed | Mutants, mutate.net | Mutato | Score, mutate.net | Mutato |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator, C#, unit | 20.8 s | 19.0 s | **0.91×** | 15.9 s | 15.8 s | **0.99×** | 604 | 348 | 87.7% | 85.9% |
| Calculator, C#, unit and integration | 28.6 s | 23.2 s | **0.81×** | 19.7 s | 20.8 s | **1.06×** | 604 | 348 | 98.2% | 96.8% |
| Calculator, F#, unit and integration | 33.7 s | 32.0 s | **0.95×** | 19.5 s | 25.8 s | **1.32×** | 508 | 302 | 96.5% | 94.7% |
| Bank, C#, unit | 47.8 s | 38.1 s | **0.80×** | 36.8 s | 31.7 s | **0.86×** | 4,162 | 2,483 | 39.9% | 41.6% |
| Bank, C#, unit and integration | 4 min 14 s | 4 min 4 s | **0.96×** | 3 min 50 s | 4 min 1 s | **1.05×** | 4,652 | 2,564 | 79.8% | 80.0% |
| Bank, F#, unit | 91.4 s | 59.0 s | **0.65×** | 63.4 s | 43.6 s | **0.69×** | 3,689 | 2,348 | 47.2% | 38.5% |
| Bank, F#, unit and integration | 2 min 38 s | 2 min 42 s | **1.03×** | 2 min 7 s | 2 min 15 s | **1.07×** | 3,735 | 2,370 | 79.8% | 75.0% |

**With all tests the two take about the same time on the Bank, and mutate.net tests 58 to 81% more mutants in it.** On the Calculator a first run of mutate.net takes 5 to 23% longer, and a repeat run takes the same time or less.
Mutato is clearly faster on the unit tests of the Bank alone. mutate.net uses 1.5 to 2.3 times the processor time, because it runs up to three test processes per core while cores are idle; Mutato runs 3 in all.
With 4 processes for every tool, mutate.net and Mutato are close on the C# Calculator (23.1 s and 21.3 s), and Mutato is 1.7× as fast on the Bank with all tests (3 min 39 s against 6 min 12 s), where mutate.net
gains most from processes beyond the number of cores. Stryker.NET, which starts 2 by itself on this machine, takes 2 min 33 s and 16 min 33 s with 4: then mutate.net is 6.6× and 2.7× as fast.

preview7 was slower than Mutato 0.9.10 on five of six runs, and preview8 faster on five of six. What changed is in [performance.md](performance.md#what-mutato-shows).

### Three tools on five open source projects

Five real projects at fixed revisions ([which ones, and how to repeat it](real-projects.md)), on the same container as the samples (4 vCPUs, 16 GB), with 4 processes for every tool.
All runs were made on one day, because the speed of a cloud machine changes from day to day. mutate.net (the final preview9 code) and Mutato 0.9.15 took turns, three runs each and
five on Polly, and the times are medians. Mutato ran five times on YamlDotNet and Mapster too, but those two extra rounds count only for its verdicts. Stryker.NET 5.2.0 ran once right after them, because it takes the longest.

| Project | Time, mutate.net | Mutato | Stryker.NET | Mutants, mutate.net | Mutato | Stryker.NET | Score, mutate.net | Mutato | Stryker.NET |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Scriban | 27 min 44 s | 5 min 21 s | 68 min 18 s | 21,286 | 8,912 | 11,949 | 66.0% | 71.3% | 63.7% |
| YamlDotNet | 33 min 45 s | 14 min 2 s | 56 min 27 s | 10,859 | 4,470 | 5,836 | 66.3% | 69.8% | 65.7% |
| Mapster | 25 min 32 s | 4 min 9 s | 29 min 41 s | 4,650 | 2,007 | 2,539 | 66.0% | 68.2% | 64.3% |
| Polly | 13 min 57 s | 67 s | 16 min 17 s | 1,953 | 482 | 942 | 85.3% | 91.3% | 79.9% |
| MoreLINQ | 3 min 51 s | 37 s | 5 min 19 s | 4,651 | 1,259 | 2,642 | 84.0% | 84.4% | 80.7% |

| Project | CPU time per mutant, mutate.net | Mutato | Stryker.NET | Peak memory, mutate.net | Mutato | Stryker.NET |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Scriban | 278 ms | 129 ms | 1,250 ms | 11.3 GB | 9.7 GB | 12.6 GB |
| YamlDotNet | 677 ms | 456 ms | 2,063 ms | 2.4 GB | 3.0 GB | 5.8 GB |
| Mapster | 1,214 ms | 429 ms | 2,522 ms | 3.6 GB | 3.3 GB | 11.1 GB |
| Polly | 457 ms | 247 ms | 1,395 ms | 1.8 GB | 2.4 GB | 7.6 GB |
| MoreLINQ | 147 ms | 78 ms | 419 ms | 3.3 GB | 1.4 GB | 4.7 GB |

- **Mutato is the fastest on all five,** 2.4 to 13 times as fast as mutate.net, with 25 to 43% as many mutants. It also uses 33 to 65% less processor time for each mutant.
- **mutate.net is faster than Stryker.NET on all five:** 1.2× on Mapster and Polly, 1.4× on MoreLINQ, 1.7× on YamlDotNet and 2.5× on Scriban, with about twice as many mutants.
- **Why mutate.net needs longer than Mutato:** it runs more mutants, sends every request to a separate test process, and gives a mutant a fresh process where the code keeps state between tests. [What was done about it, and what is left](performance.md#large-real-projects).
- **Polly is mostly waiting.** Many of its mutants hang, and a test process waits up to 10 s for each, so the processor is nearly idle with 4 processes. Without `--concurrency`, mutate.net
  starts up to 12 processes there, and one such run took 6 min 7 s. The table has 4 for every tool.
- **The verdicts:** on Scriban, YamlDotNet, Mapster and MoreLINQ no verdict of mutate.net changed between its three runs, over 41,000 mutants. On Polly 4 of 1,953 changed in five runs
  ([why](real-projects.md#verdicts-that-differ)). Mutato's changed on four of the five: up to 141 on YamlDotNet, 62 on Mapster, 13 on Polly and 9 on Scriban. Stryker.NET's were compared on
  two projects: 0 changed on Polly and 17 on YamlDotNet (below).
- **Stryker.NET on Polly** needs two settings: the runner for Microsoft.Testing.Platform, which Stryker.NET calls a preview, and `MinVerSkip=true`, because its test processes cannot load
  Polly with the version that MinVer gives it. Without that, none of its mutants gets a verdict. It also ran three times on another machine, in turns with mutate.net: 912 to 1,446 s
  (median 1,190 s) against 803 to 957 s (884 s), so mutate.net was 1.35× as fast there.
- **Stryker.NET on YamlDotNet, twice on another machine:** 3,006 and 2,730 s, next to 1,753 s for one run of mutate.net. Between the two runs 17 of Stryker.NET's 4,702 tested mutants
  changed between found and survived. Made by hand, all 17 pass the whole test suite, so the "found" verdicts are wrong. mutate.net has 15 of the 17 and reports each as survived.

### mutate.net on its own code

The whole solution, all 12 projects, mutated with mutate.net and tested by its own xUnit v3 tests on 2026-12-24 (4 vCPUs, 15 GB): **24,109 of
24,279 mutants killed, 99.3%**, and **the 12 runs took 3 h 24 min**, one project after the other.

| Project | Mutants | Killed | Survived | Score | Run time |
| --- | ---: | ---: | ---: | ---: | ---: |
| `Mutate.Core` | 4,589 | 4,575 | 14 | 99.69% | 6 min 29 s |
| `Mutate.Mtp` | 2,151 | 2,114 | 37 | 98.28% | 19 min 37 s |
| `Mutate.CSharp` | 5,731 | 5,651 | 80 | 98.60% | 1 h 22 min |
| `Mutate.FSharp` | 3,033 | 3,030 | 3 | 99.90% | 26 min 21 s |
| `Mutate.JavaScript` | 509 | 509 | 0 | 100.00% | 22 min 43 s |
| `Mutate.Rust` | 539 | 539 | 0 | 100.00% | 2 min 55 s |
| `Mutate.Go` | 454 | 454 | 0 | 100.00% | 4 min 26 s |
| `Mutate.Python` | 725 | 725 | 0 | 100.00% | 8 min 46 s |
| `Mutate.Cli` | 4,745 | 4,739 | 6 | 99.87% | 17 min 10 s |
| `Mutate.Tool` | 12 | 12 | 0 | 100.00% | 38 s |
| `Mutate.Dashboard` | 1,364 | 1,363 | 1 | 99.93% | 2 min 58 s |
| `Mutate.Runtime` | 427 | 398 | 29 | 93.21% | 9 min 45 s |
| **All** | **24,279** | **24,109** | **170** | **99.30%** | **3 h 24 min** |

Apart, not counted as mutants: 249 timeouts, 180 hit limits, 190 compile errors and 13 runtime errors. These are single runs of
mutate.net alone. Stryker.NET and Mutato were run on newer code two days later: see [below](#three-tools-on-mutatenets-own-code). How the times were taken is in
[benchmarks.md](benchmarks.md#mutatenet-on-its-own-code), and the newest run, with each mutant that is left, in [self-mutation.md](self-mutation.md).

### Three tools on mutate.net's own code

**Windows, Preview 9.** Each tool on all 21 projects of mutate.net (commit `3169b00`) with the same tests: Windows 11, 8 of 16 logical processors, 8 processes at once,
on a PC in normal use, so the times are approximate. Draft: what says "open" comes with the last runs.

| Project | mutate.net: time | Score | CPU time and memory | Mutato: time | Score | CPU time and memory | Stryker.NET: time | Score | CPU time and memory |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Mutate.CSharp` | open |  |  | 2 h 14 min | 97.5% of 2,549 | 894 min, 6.2 GB | 12 h 56 min | 75.6% of 5,590 | 5,234 min, 47.4 GB |
| `Mutate.Cli` | open |  |  | 8 h 38 min | 96.5% of 3,735 | 3,104 min, 9.2 GB | open |  |  |
| `Mutate.Mtp` | open |  |  | 23 min 49 s | 85.1% of 2,800 | 128 min, 5.0 GB | 1 h 46 min | 81.3% of 3,613 | 557 min, 28.7 GB |
| `Mutate.FSharp` | open |  |  | 30 min 36 s | 98.0% of 2,010 | 184 min, 6.2 GB | 2 h 44 min | 62.0% of 3,035 | 925 min, 8.4 GB |
| `Mutate.Core` | open |  |  | 8 min 28 s | 89.0% of 4,925 | 49 min, 2.8 GB | 29 min 17 s | 88.6% of 6,287 | 168 min, 6.2 GB |
| `Mutate.Dashboard` | open |  |  | 25 min 30 s | 97.8% of 1,290 | 147 min, 7.4 GB | 1 h 38 min | 97.0% of 1,788 | 511 min, 12.8 GB |
| `Mutate.JavaScript` | open |  |  | 8 min 48 s | 98.2% of 271 | 35 min, 3.1 GB | 1 h 34 min | 98.5% of 388 | 673 min, 39.0 GB |
| `Mutate.Dashboard.Client` | open |  |  | 8 min 36 s | 100.0% of 159 | 39 min, 6.5 GB | cannot compile its changes |  |  |
| `Mutate.Java` | open |  |  | 5 min 30 s | 99.1% of 548 | 23 min, 2.7 GB | 22 min 9 s | 98.5% of 654 | 106 min, 3.1 GB |
| `Mutate.Cpp` | open |  |  | 7 min 35 s | 98.8% of 480 | 33 min, 2.8 GB | 39 min 20 s | 99.2% of 622 | 194 min, 3.1 GB |
| `Mutate.Python` | open |  |  | 7 min 22 s | 100.0% of 352 | 17 min, 2.6 GB | 29 min 7 s | 97.7% of 440 | 88 min, 2.1 GB |
| `Mutate.Go` | open |  |  | 2 min 34 s | 99.6% of 243 | 9 min, 1.3 GB | 19 min 18 s | 99.7% of 303 | 90 min, 2.2 GB |
| `Mutate.Rust` | open |  |  | 3 min 18 s | 99.7% of 331 | 12 min, 2.4 GB | 22 min 19 s | 100.0% of 420 | 110 min, 3.1 GB |
| `Mutate.Php` | open |  |  | 4 min 28 s | 95.7% of 278 | 16 min, 2.8 GB | 14 min 7 s | 88.7% of 372 | 54 min, 3.0 GB |
| `Mutate.Compiled` | open |  |  | 6 min 21 s | 94.6% of 168 | 28 min, 4.4 GB | 10 min 34 s | 89.1% of 238 | 40 min, 3.3 GB |
| `Mutate.Assembly` | open |  |  | 97 s | 99.8% of 1,123 | 9 min, 2.8 GB | 3 min 37 s | 94.9% of 1,576 | 23 min, 7.1 GB |
| `Mutate.Runtime` | open |  |  | finds no mutants |  |  | 26 min 5 s | 94.7% of 319 | 117 min, 9.1 GB |
| `Mutate.Tool` | open |  |  | no test reaches a mutant |  |  | 52 min 20 s | 100.0% of 11 | 292 min, 11.5 GB |
| `Mutate.Tree` | open |  |  | 63 s | 97.9% of 192 | 4 min, 2.6 GB | 88 s | 97.0% of 303 | 6 min, 2.0 GB |
| `Mutate.Site` | open |  |  | 35 s | 100.0% of 446 | 2 min, 0.8 GB | 2 min 32 s | 99.6% of 544 | 14 min, 1.9 GB |
| `Mutate.Testing` | open |  |  | 13 s | 77.8% of 9 | 0 min, 0.5 GB | 26 s | 90.9% of 11 | 1 min, 0.9 GB |

- **The score** is killed mutants, timeouts included, of all mutants with a verdict. Compile errors and what a tool leaves out are not in the number.
- **Mutato leaves kills out that it could not confirm:** 2,047 of 4,596 in `Mutate.CSharp`, 368 of 2,378 in `Mutate.FSharp` and 177 of 2,977 in `Mutate.Mtp`.
- **Stryker.NET's 62% in `Mutate.FSharp`** comes from static code: 1,081 of its 1,129 survivors are there. Without them it is about 96%.
- **Mutato has no result for `Mutate.Tool`, on Windows or Linux.** The tests of this project start the finished program as a process of its own. Mutato runs the tests inside its own process
  and sees only the code that runs there, so for it no test reaches a mutant, and it stops with that message. In mutate.net and Stryker.NET the started program learns which mutant is active.
- **Two projects needed a changed test project for Stryker.NET.** It finds a project only when the test project refers to it directly. With such a reference `Mutate.Assembly` works, and all
  three tools ran with it. `Mutate.Dashboard.Client`, a Blazor WebAssembly app, still has no result: Stryker.NET cannot compile its changed version (CS8805).

**Linux, Preview 9.** The same projects, commit and tests on a cloud container with 4 processors, 4 processes at once and nothing else running.
Draft: what says "open" comes with the last runs.

| Project | mutate.net: time | Score | CPU time and memory | Mutato: time | Score | CPU time and memory | Stryker.NET: time | Score | CPU time and memory |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Mutate.CSharp` | 2 h 19 min | 95.8% of 8,946 | 510 min, 5.0 GB | 2 h 54 min | 97.4% of 4,576 | 669 min, 12.8 GB | no result |  |  |
| `Mutate.Cli` | open |  |  | open |  |  | open |  |  |
| `Mutate.Mtp` | 59 min 16 s | 84.2% of 5,940 | 124 min, 11.0 GB | 16 min 4 s | 84.0% of 2,925 | 45 min, 10.2 GB | 2 h 34 min | 83.4% of 3,603 | 481 min, 13.2 GB |
| `Mutate.FSharp` | 26 min 40 s | 98.0% of 4,423 | 90 min, 3.8 GB | 21 min 58 s | 98.1% of 2,375 | 82 min, 3.5 GB | 1 h 44 min | 64.5% of 3,032 | 390 min, 4.4 GB |
| `Mutate.Core` | 10 min 26 s | 89.4% of 9,957 | 24 min, 1.9 GB | 10 min 41 s | 89.0% of 4,944 | 40 min, 2.2 GB | 37 min 44 s | 85.4% of 6,278 | 132 min, 6.8 GB |
| `Mutate.Dashboard` | 42 min 14 s | 98.3% of 2,637 | 130 min, 4.1 GB | 23 min 45 s | 97.9% of 1,333 | 80 min, 3.9 GB | 1 h 55 min | 97.4% of 1,788 | 304 min, 10.1 GB |
| `Mutate.JavaScript` | 32 min 31 s | 98.8% of 598 | 109 min, 3.8 GB | 6 min 35 s | 98.2% of 280 | 19 min, 2.3 GB | no result |  |  |
| `Mutate.Dashboard.Client` | 13 min 36 s | 99.4% of 1,079 | 30 min, 4.0 GB | 6 min 34 s | 100.0% of 158 | 21 min, 3.8 GB | no result |  |  |
| `Mutate.Java` | 10 min 19 s | 99.1% of 1,032 | 31 min, 1.6 GB | 3 min 53 s | 99.1% of 565 | 11 min, 1.5 GB | 17 min 31 s | 98.8% of 654 | 58 min, 2.0 GB |
| `Mutate.Cpp` | 14 min 39 s | 99.0% of 994 | 40 min, 1.7 GB | 5 min 3 s | 98.4% of 503 | 17 min, 1.4 GB | 32 min 13 s | 99.0% of 622 | 104 min, 1.9 GB |
| `Mutate.Python` | 11 min 33 s | 100.0% of 764 | 31 min, 1.7 GB | 5 min 14 s | 100.0% of 367 | 9 min, 1.3 GB | 24 min 40 s | 97.5% of 440 | 75 min, 2.6 GB |
| `Mutate.Go` | 5 min 17 s | 100.0% of 491 | 13 min, 1.2 GB | 1 min 57 s | 99.6% of 243 | 5 min, 1.2 GB | 11 min 15 s | 99.7% of 303 | 35 min, 1.7 GB |
| `Mutate.Rust` | 7 min 40 s | 100.0% of 654 | 23 min, 1.6 GB | 2 min 27 s | 99.7% of 331 | 6 min, 1.2 GB | 18 min 18 s | 100.0% of 420 | 47 min, 1.7 GB |
| `Mutate.Php` | 39 min 20 s | 92.6% of 609 | 108 min, 1.7 GB | 5 min 33 s | 96.1% of 285 | 15 min, 1.4 GB | 1 h 2 min | 90.1% of 372 | 205 min, 2.3 GB |
| `Mutate.Compiled` | 10 min 12 s | 98.6% of 369 | 23 min, 3.4 GB | 4 min 7 s | 98.2% of 171 | 13 min, 2.9 GB | 10 min 24 s | 92.9% of 238 | 23 min, 2.7 GB |
| `Mutate.Assembly` | 3 min 30 s | 99.7% of 2,421 | 12 min, 1.7 GB | 82 s | 99.9% of 1,123 | 4 min, 1.4 GB | no result |  |  |
| `Mutate.Runtime` | 14 min 54 s | 95.6% of 564 | 38 min, 4.0 GB | no result |  |  | 23 min 5 s | 95.1% of 309 | 73 min, 4.3 GB |
| `Mutate.Tool` | 8 min 51 s | 52.9% of 17 | 30 min, 3.8 GB | no result |  |  | 41 min 32 s | 54.5% of 11 | 151 min, 5.7 GB |
| `Mutate.Tree` | 1 min 56 s | 99.8% of 434 | 4 min, 1.6 GB | 75 s | 99.5% of 192 | 2 min, 1.3 GB | 90 s | 99.0% of 303 | 4 min, 1.7 GB |
| `Mutate.Site` | 31 s | 100.0% of 769 | 1 min, 1.0 GB | 17 s | 100.0% of 446 | 1 min, 0.9 GB | 89 s | 99.6% of 544 | 5 min, 1.8 GB |
| `Mutate.Testing` | 29 s | 95.5% of 22 | 0 min, 0.5 GB | 8 s | 77.8% of 9 | 0 min, 0.4 GB | 26 s | 90.9% of 11 | 1 min, 0.5 GB |

- **Stryker.NET ran out of memory on two projects here.** On `Mutate.CSharp` the system ended it after 1 h 42 min and on `Mutate.JavaScript` after 57 min, without a report: the machine has 16 GB.
  On Windows, with 80 GB, it finished both and needed 47.4 and 39 GB. mutate.net and Mutato finished both projects here.

**Linux and Windows, Preview 8.** mutate.net, Stryker.NET 5.2.0 and Mutato 0.9.10 on the same commit of mutate.net (`1dda211`, 2026-12-26), with the same tests: one run per tool
and project. The 16 projects that all three could test:

| | mutate.net | Stryker.NET | Mutato |
| --- | ---: | ---: | ---: |
| Mutants the tests ran against | 32,828 | 21,690 | 17,134 |
| Killed | 32,038 of 32,207 | 19,077 of 21,377 | 16,709 of 16,818 |
| Score | 99.5% | 89.2% | 99.4% |
| Time, one project after the other | 7 h 37 min | 16 h 21 min | 3 h |
| Mutants run per minute | 72 | 22 | 95 |
| CPU time, the 13 projects in the cloud | 1,217 min | 2,708 min | 497 min |
| Highest peak memory, the 13 projects in the cloud | 10.7 GB | 28.4 GB | 9.1 GB |

The rows are in [2026-12-26-three-tools.jsonl](../bench/results/2026-12-26-three-tools.jsonl). Time in minutes for each project:

| Project | Ran on | mutate.net | Stryker.NET | Mutato |
| --- | --- | ---: | ---: | ---: |
| `Mutate.CSharp` | cloud | 254.3 | 522.4 | **110.1** |
| `Mutate.Core` | cloud | 11.6 | 17.9 | **4.7** |
| `Mutate.Assembly` | cloud | 3.2 | 9.0 | **0.7** |
| `Mutate.Java` | cloud | 6.7 | 13.2 | **2.6** |
| `Mutate.Cpp` | cloud | 9.1 | 22.8 | **3.3** |
| `Mutate.Python` | cloud | 5.5 | 18.3 | **3.1** |
| `Mutate.Rust` | cloud | 2.5 | 10.1 | **1.2** |
| `Mutate.JavaScript` | cloud | 18.1 | 81.1 | **3.1** |
| `Mutate.Go` | cloud | 3.4 | 8.9 | **1.0** |
| `Mutate.Php` | cloud | 4.9 | 8.7 | **1.6** |
| `Mutate.Tree` | cloud | 0.7 | 1.0 | **0.3** |
| `Mutate.Compiled` | cloud | 3.4 | 7.1 | **0.9** |
| `Mutate.Testing` | cloud | 0.3 | 0.4 | **0.1** |
| `Mutate.Mtp` | PC | 48.2 | 40.4 | **11.0** |
| `Mutate.FSharp` | PC | 42.7 | 139.3 | **16.1** |
| `Mutate.Dashboard` | PC | 42.0 | 80.5 | **20.2** |
| `Mutate.Cli` | PC | 140.6 | not run whole | **16.9** |
| `Mutate.Dashboard.Client` | PC | 5.5 | does not build it | **3.7** |

- **Mutato was the fastest on every project that it could test,** about 2.5 times as fast as mutate.net over the 16, with about half as many mutants. It also
  got through more mutants per minute, and used the least processor time and memory. `Mutate.Runtime` and `Mutate.Tool` are not in the table: Mutato makes no
  mutants in the first, because its types carry `[ExcludeFromCodeCoverage]`, and no test reaches those of the second inside its test process.
- **mutate.net was about 2.1 times as fast as Stryker.NET,** and tested half as many mutants again. Stryker.NET was faster on `Mutate.Mtp`.
- **mutate.net's times are from before [the tests that matter first](performance.md#the-tests-that-matter-first).** That change makes the slowest mutants of
  `Mutate.CSharp` several times faster. The whole project has not been timed again.
- **The scores favour mutate.net:** the tests were written to kill the mutants that mutate.net had left.
- **Stryker.NET left 2,501 mutants in 19 projects.** mutate.net made the same change and killed it in 2,244 of them. At least 2,200 are in static fields, where
  Stryker.NET keeps its test process running, so the changed value is never used. mutate.net does not make 132 of the 2,501.
- **How it ran:** the cloud is a Linux container with 4 processors, 4 processes at once. The PC runs Windows 11, with every tool held to 8 of its 16 logical
  processors, 8 processes at once, and was in normal use meanwhile. Tests that take over 5 seconds were left out for every tool. Mutato counts a timeout as
  killed; here timeouts are left out of the score of every tool. Peak memory is a sum over all processes, so shared memory counts more than once.

### preview7

Measured on 2026-12-22 with a Release package of the preview7 code with every feature merged (commit 46b58b8),
next to preview6 from NuGet, Stryker.NET 5.2.0 and StrykerJS 10.2.0. Everything ran on one cloud container
(4 vCPUs, Ubuntu 24.04, .NET SDK 11.0.101, Node.js 22.24.0), one run at a time, from clean build output and without cached
results, through `bench/measure_run.py`. Times are medians of the runs in the Runs column. The small projects had a warm-up
run first; Mutate.Core, Bank and the command runner did not.
"Mutants tested" is Killed + Survived. Timeouts and compile errors do not count as mutants, so they have columns of their
own. These builds still reported a hit limit as a timeout, so Timeouts holds both.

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

JavaScript/TypeScript: the same calculator with 7 tests on every test runner StrykerJS supports, StrykerJS with `perTest`
coverage and its default concurrency.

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
  and a 30 s time limit it does not need (143 s for the whole run, one run). Strings no longer count.
- **preview6 and preview7 tested the same mutants on Mutate.Core and Bank,** so those two rows compare speed only. On F#, preview7 tests
  more: 77 mutants against 57.
- **preview7 is as fast as preview6** within what runs vary by here: Bank took 182 to 215 s with preview7 and 172 to 191 s with
  preview6 (3 runs each), Mutate.Core 68 to 74 s and 80 to 88 s.
- **preview6 cannot run** VSTest projects, TUnit projects with a failing `[Explicit]` test or the six new JavaScript runners.
- **The command runner is slower than StrykerJS** because this build ran half the cores' worth of commands at once (2
  here) and StrykerJS one per core (4). `--concurrency 3` made them level. The released preview7 starts with 2 as well,
  but adds more when cores sit idle.
- **Tap is level:** both tools start a Node.js process per test file for every mutant.
- StrykerJS ran Cucumber 12, because it fails on Cucumber 13 here; mutate.net runs both.
- **Kill confirmation** (`--confirm-kills`, off by default) added about 2 s on Mutate.Core: 1,629 kills confirmed, no flaky
  test found (2 runs of an earlier preview7 build).
- **Fixed `--concurrency` runs on Linux are faster** than in preview6: each test request lost 40 ms to a delayed
  acknowledgement (Mutate.Core at 4 hosts: 54.5 s, before 71.9 s). See
  [performance.md](performance.md#delayed-acknowledgements-on-linux).
- **Blazor:** mutate.net mutates the `.razor` files. Stryker.NET and preview6 make none there, so an untested
  button or a missing parameter does not show in their reports.
- **Architecture tests:** Stryker.NET makes no mutants for them. mutate.net makes `arch.*` mutants, 250 on the Bank's
  `Bank.Application`, and tests each in a process of its own.
- stryker-netx, Walker, StrykerRunner and Faultify drive VSTest only, so they cannot run TUnit projects. None of the other
  C# tools were run again; their numbers are in the preview3 table.
- More per feature is in [benchmarks.md](benchmarks.md).

### C#, preview3 and preview5

In this table and the next two, "Mutants" and "Mutants tested" still include timeouts and compile errors.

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

`bench/enterprise/Bank`, since replaced by the [Bank sample](../samples/README.md), was a generated banking-style solution (Domain, Application and Infrastructure projects, 147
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

- **preview5 closes the gap.** With the hit limit, the two endless-loop mutants end at once: the
  mutant phase on Vitest took 3.8 s instead of 8.2 s. preview5 was 1.2× slower than StrykerJS on Vitest
  (4.8 s against 4.1 s) and 1.8× faster on Jest (4.4 s against 8.1 s). The rows without a version are preview3.
- **Why preview3 was slower here.** Two mutants make the loop on line 36 of `calc.ts` endless (its condition to
  `true`, and `i++` to `i--`). preview3 let each run until the 5 s timeout: its `mutants` phase took 8.2 s while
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
| **mutate.net** (`dotnet-mutate`) | 1.0.0-preview7, Dec 2026 | A fast, cross-platform, polyglot mutation testing tool for .NET, JavaScript/TypeScript, Python, Go and Rust | Mutant schemata: all mutants in one build, switched at run time; per-test coverage; warm test hosts; result cache | MTP, VSTest (preview7); Vitest, Jest, and from preview7 Mocha, Jasmine, Karma, Cucumber, Tap, command; cargo, go test, pytest | Ran on everything |
| **Stryker.NET** (`dotnet-stryker`) | 5.2.0, Nov 2026 | The reference .NET tool | Mutant schemata, per-test coverage, mutation levels, since/baseline incremental | VSTest, MTP | Ran on both C# projects |
| **StrykerJS** (`@stryker-mutator/core`) | 10.2.0 | The reference JS/TS tool | Mutant schemata, per-test coverage, hit limit for endless loops, static-mutant detection, checker plugins (TypeScript) to drop invalid mutants, incremental mode | Vitest, Jest, Mocha, Karma, Jasmine, Cucumber, Tap, command | Ran on every JS sample (Cucumber 12, not 13) |
| **Mutato** (`mutato`) | 0.9.10, Dec 2026, preview | A new C# tool with early F# support, MIT | Mutant schemata through a wrapper around the compiler, per-test coverage, warm processes that call the test framework directly; history of earlier runs, with opt-in reuse | xUnit, NUnit, MSTest, TUnit; MTP and VSTest | Ran on the Calculator (C#, F#), the C# Bank and 18 projects of mutate.net |
| **PIT** (`pitest-maven`) | 1.24.0 | The reference Java tool | Changes the bytecode, so nothing is compiled again; per-test coverage | JUnit 5, through its plugin, here | Ran on both Java samples |
| **Mull** (`mull-runner`) | 0.40.0 | Mutation testing for C and C++ | A clang plugin puts every mutant into LLVM's intermediate code in one build; runs the whole test program for each mutant, and leaves out mutants on lines that no test reaches | Runs a test program as a whole | Ran on the C and C++ samples, with clang 18 |
| **Infection** (`infection/infection`) | 0.35.16 | The reference PHP tool | Changes the source through its syntax tree; tests chosen by coverage; a PHPUnit process per mutant | PHPUnit here | Ran on both PHP samples |
| **stryker-netx** (`dotnet-stryker-netx`) | 3.3.13, Jun 2026 | Community fork of Stryker.NET 4.14.1 for .NET 10 with `.slnx` support | Schemata; 26/43/50 mutators by `--mutation-profile`; 5 equivalent-mutant filters | VSTest only; test projects net8.0 to net10.0 | Calculator ran; Mutate.Core failed |
| **FrameShift** (`NetEvolve.FrameShift.Execution`) | 0.29.168, Oct 2026 | Execution check for the FrameShift analyzer | Recompiles the given source files once per mutant against a built test output and reads the test host's exit code | Any (runs the test host) | Calculator ran with a workaround; Mutate.Core failed |
| **Walker** (`Walker.Cli`) | 0.1.0-preview.3, Oct 2026 | Diff-aware mutation testing for CI and AI agents | One `dotnet build` per mutant of the changed lines; mutant and time budgets; isolated worktree; JSON for agents | VSTest only | Ran on both, with 6 operators |
| **Faultify** | 0.2.0, Feb 2021 | IL-level mutation testing | Rewrites compiled IL with Mono.Cecil | VSTest | Crashes on Linux (named memory maps are Windows-only) |
| **Sabota** | 0.5.2, Dec 2026 | Mutation testing for F# | FSharp.Compiler.Service AST, source-text mutation, a rebuild per category batch | dotnet test | Not run. For F#, Mutato was measured |

`faultify.cli` 0.0.2 is an earlier package of the same Faultify CLI.

### Wrappers, companions and other tools

| Tool | Version, release | What it is | Result here |
| --- | --- | --- | --- |
| **StrykerRunner** | 1.2.0, May 2026 | Runs the installed Stryker.NET once per source project of a solution and merges the JSON reports into one HTML report. Cannot pass Stryker options, so VSTest only. | Ran after changing a `..\` ProjectReference to `../`, which it cannot read on Linux. About 1.3 s over Stryker.NET alone. |
| **stryker-agent** | 0.1.2, Jan 2026 | Answers questions about a Stryker.NET report for AI agents: summary, files, mutants, one mutant, export to JSONL or SQLite. Runs nothing. | Works. Its score counts compile errors in the denominator: 33.3% on Mutate.Core where Stryker.NET reports 37.9%. |
| **Penghou mutation harness** (`mh`) | 0.1.0-preview.6, Dec 2026 | Orchestration and evidence layer over Stryker.NET 4.2.0, StrykerJS and cargo-mutants: campaign plans, activation checks, count reconciliation, SHA-256 evidence seals. No mutators. | Not run: it needs a campaign config, and its Stryker.NET adapter is qualified on Windows only. |
| **JitTest** | 1.0.1, Feb 2026 | Asks an LLM (Ollama or GitHub Models) to guess the intent of a git diff, invent a few realistic mutants and write throw-away tests that catch them. A test generator, not a mutation score. | Not run: no LLM endpoint here. |

### Features side by side

| Feature | mutate.net | Stryker.NET 5.2 | Mutato 0.9 | StrykerJS 10.2 | stryker-netx | FrameShift | Walker |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Mutant schemata (one build) | Yes | Yes | Yes | Yes | Yes | No | No (experimental switch mode) |
| Per-test coverage | Yes | Yes | Yes | Yes | Yes | No | Coverage-based test choice |
| Endless-loop detection | Hit limit by default in every language, plus a timeout for deadlocks and awaits that never complete; counted as killed once a second look confirms it (preview9) | Timeout only | Guards for loops, recursion and awaits, and a timeout; counted as killed | Hit limit | Timeout only | Timeout only | Timeout only |
| Microsoft.Testing.Platform | Yes | Yes | Yes | n/a | No | Yes | No |
| VSTest | Yes (preview7) | Yes | Yes | n/a | Yes | Yes | Yes |
| .NET 11 projects | Yes | Yes | Not checked | n/a | No | Yes | Yes |
| Incremental runs | Result cache, `--since`, portable incremental file (preview5) | `--since`, baseline | `--since`; opt-in `--reuse` from its run history | Incremental file | `--since`, baseline | No | Git diff only |
| Score thresholds, failing exit code | Yes (preview5), shown in every report | Yes | Yes | Yes | Yes | No (by design) | Exit codes 0 to 3 |
| Mutant or time budget | `--max-mutants`, `--time-budget` (preview6) | No | Per-mutant timeout | No | No | Per-mutant timeout | `--max-mutants`, total budget |
| Solution-wide run | `--solution`, `--project-filter` (preview5); several projects and test projects, of several languages, in one run (preview8) | `--solution` | Several projects in one run | n/a | `--solution`, `--all-projects` | No | No |
| Equivalent-mutant filters | 11 filters, compile check per mutant (preview6) | Compile check | Compile check; skips logging, debug code and disposal | Checker plugins | 5 filters | Build check | No |
| Reports | JSON, HTML, Markdown, Stryker schema, own dashboard (preview5), GitHub job summary, JSON summary on stdout (preview6), TOON, PDF (preview7) | JSON, HTML, dashboard | HTML, Stryker schema, live terminal view, early desktop window | JSON, HTML, dashboard, and more | JSON, HTML, dashboard | Console, HTML, Markdown, GitHub summary | Text, JSON |
| Line, branch and method coverage in the report | All languages; no branches in Go and Rust (preview8) | No | Not checked | No | No | Not checked | Not checked |
| Report format | Own JSON schema, and mutation-testing-report-schema (preview5) | mutation-testing-report-schema | mutation-testing-report-schema | mutation-testing-report-schema | mutation-testing-report-schema | Own | Own |
| Languages | C#, F# (preview6), JS/TS, Rust, Go, Python; experimental: Java, C, C++, PHP, assembly, and compiled WebAssembly, machine code and LLVM IR (preview8) | C# | C#, F# (early) | JS/TS | C# | C# | C# |
| Test filter | `--test-filter`, `dotnet test --filter` syntax (preview5) | `--test-case-filter` | `--test-class`, `--exclude-test-class` | `testFiles`, by file | `--test-case-filter` | No | No |
| Dashboard | Own, self-hosted, with badges and history (preview5); as a Windows, systemd or launchd service or a container (preview7) | Stryker dashboard service | No | Stryker dashboard service | Stryker dashboard service | No | No |
| Source-generated code | IL mutation, `--il generated` (preview5) | No | Generated files, `--include-generated` | n/a | No | No | No |
| Mutation levels or profiles | Profiles `default`/`strong`/`all` and Stryker's levels (preview6) | Levels | An option per extra mutator | n/a | Levels and profiles | No | No |
| Static mutants | Flagged, fresh process, `--ignore-static` (preview6) | No | Fresh process | `ignoreStatic` | No | No | No |
| Kill confirmation (flaky tests) | `--confirm-kills` (preview7) | No | On by default | No | No | No | `--confirm-kills` |
| Check of the verdicts | `--audit <percent>`: every test in a fresh process, reused verdicts included (after preview8) | No | `--audit-percent` | No | No | No | No |
| Suggested tests for survivors | `report suggest-tests`, opt-in LLM (preview7) | No | No; MCP server for coding agents | No | No | No | No |
| FsCheck and CsCheck tests | Fixed inputs, 17 mutators for each kind of test (preview7) | Runs them with random inputs; verdicts change between runs | Not checked | n/a | Not checked | Not checked | Not checked |
| Architecture tests (NetArchTest, ArchUnitNET) | Found on their own, 13 `arch.*` mutators, run on the original assembly (preview7) | No mutators for them | No mutators for them | n/a | No mutators for them | No mutators for them | No mutators for them |
| Playwright for .NET tests | 9 mutators that a browser notices, 6 for page objects, 5 s instead of 30 s waits (after preview7) | No mutators for them | No mutators for them (not in its documentation) | n/a | No mutators for them | No mutators for them | No mutators for them |
| Blazor `.razor` files | C# and markup, 17 `blazor.*` mutators, tested with bUnit (preview7) | No (`.cs` and code-behind only) | Not checked | n/a | Not tried | Not tried | Not tried |
| Razor Pages and MVC views (`.cshtml`) | C# and markup, 14 `razorpages.*` mutators, tested over HTTP (after preview7) | No (`.cs` only) | Not checked | n/a | Not tried | Not tried | Not tried |
| Leaving mutants out | Comments for a line or a block, in every language; an attribute and ignored methods for C# and F#; levels in `.editorconfig`; mutators, files and line ranges. A name that does not exist stops the run (preview9, [how](leaving-mutants-out.md)) | `// Stryker disable` comments, `[ExcludeFromCodeCoverage]`, ignored methods and mutators, files | Files and line ranges; skips types with `[ExcludeFromCodeCoverage]` | `// Stryker disable` comments, excluded mutators, plugins, files | Not checked | Not checked | Not checked |
| Several target frameworks | The one the tests load is found; `--framework`, repeatable or `all`, for one report over several (after preview7) | One, with `--target-framework` | Not checked | n/a | Not checked | Not checked | Not checked |
| MAUI apps | Through tests for `net11.0` or the Windows framework; no device tests (after preview7) | Not tried | Not tried | n/a | Not tried | Not tried | Not tried |
| Tests inside browser WebAssembly | MSTest under Node.js (after preview7) | Not tried | Not tried | n/a | Not tried | Not tried | Not tried |
| TypeScript type check | `--ts-checker` (preview6) | n/a | n/a | Checker plugin | n/a | n/a | n/a |
| Phase timings | `--timings` (preview6) | No | Yes | No | No | No | No |
| Install | .NET tool; also installers for Windows (.exe, .msi), Debian/Ubuntu (.deb) and macOS (.pkg, not tested on a Mac) and install scripts for every system, with a choice of languages, test runners, frameworks, reporters and tools; all but the .deb without an administrator (preview7). winget, apt, Homebrew and npm packages are built and not published yet | .NET tool | .NET tool | npm | .NET tool | .NET tool | .NET tool |
| TUnit projects | Yes; `[Explicit]` tests left out (preview7) | Yes, with `--test-runner mtp` | Yes | n/a | No (VSTest only) | Not tried | No (VSTest only) |

## Mutators

| Tool | Mutators | What they cover |
| --- | --- | --- |
| mutate.net, C# | 298 ids by default and 342 with `--mutator-profile all` now (227 in preview5 and 268 in preview6), plus 37 `il.*` with `--il`, plus 13 `arch.*` for architecture tests (preview7; 6 by default). With the Blazor, Razor Pages, property-test and Playwright ids, and 5 for parallel tasks, 7 for stores and 56 for reactive libraries after preview7, 449 in total | arith, rel, eq, logic, bool, unary, bit, assign, conditional, null, checked, string (25), math (51), linq (43), regex (14), pattern (12), initializer, statement, block, async (ConfigureAwait, WhenAll ↔ WhenAny), parallel (loops); the IL set covers arithmetic, comparisons, branches, bitwise and constants in compiled code |
| mutate.net, C#, FsCheck and CsCheck tests | 17 `property.*` ids (preview7), on when such tests are found | algebra (3), stateful (2), metamorphic, specification, parallel (3), equality (3), regression (3), performance |
| mutate.net, stores | `store.*` ids (after preview7): 7 for C# (Fluxor), 7 for F# (Fluxor, Elmish), 13 for JS/TS (Redux, Redux Toolkit, `useReducer`, NgRx, redux-saga), 1 for Rust (Yew), 2 for Go (Bubble Tea) | reducers, effects, dispatch, middleware, entity adapters, selectors ([stores.md](stores.md)) |
| mutate.net, reactive libraries | `rx.*` ids (after preview7): 49 for C# (Rx.NET, R3) and F#, 45 for JS/TS (RxJS), 44 for Python (RxPY), 42 for Java (RxJava, Reactor), 36 for PHP (RxPHP), 36 for Go (RxGo, ro), 13 for Rust (rxrust, futures), plus 7 `reactiveui.*` for C# | combining, inner streams, selection, time, errors, sharing, subscriptions, view models ([reactive.md](reactive.md)) |
| mutate.net, C#, Playwright | 15 `playwright.*` ids (after preview7), 9 of them on when Playwright tests are found | page (5): visibility, controls, roles, labels, links; server (4): failed answers, hidden errors, redirects, authorization; api (6): assertions, actions, state, elements, filters |
| Stryker.NET 5.2.0 | 26 | Binary expression, boolean, negate condition, conditional, assignment, prefix and postfix unary, checked, string, string empty, string method, string method to constant, interpolated string, LINQ, math, collection expression, array creation, initializer, object creation, block, statement, null coalescing, regex, is-pattern, relational and binary patterns |
| Mutato 0.9.10 | 17 kinds seen on the C# Bank by default, and 17 command-line options that add more (3 of them for F# only) | Comparison, equality, logical, arithmetic, assignment, update, unary, boolean, string, string method, return value, initializer value, forced condition, pattern, block removal, LINQ, data table; opt-in: guards, assignments, calls, numbers, `Math`, date and time units, null handling and more |
| stryker-netx 3.3.13 | 26 default, 43 Stronger, 50 All | The Stryker.NET 4.14.1 set, plus operator deletion, inline constants, constant replacement, full relational matrix, type-driven return, constructor null, naked receiver, argument propagation, match guard, switch arm deletion, `with` expression, member variable, method body replacement, async/await, ConfigureAwait, WhenAll to WhenAny, DateTime, Span/Memory, exception swap, unary operator insertion |
| FrameShift 0.29.168 | 38 | Arithmetic, relational, equality, logical and bitwise operators and assignments, increment and decrement, unary, negation, boolean, numeric, string and nullable literals, conditional, null coalescing, checked context, parenthesization, statement removal, optional argument removal, collection initializer, LINQ, Math, string methods, case conversion, `CultureInfo`, format provider, `StringComparer` and `StringComparison`, 10 regex mutators |
| Walker 0.1.0-preview.3 | 6 | Conditional boundary, equality, null handling, boolean logic, return value, arithmetic, plus custom faults from a manifest |
| Faultify 0.2.0 | 9 analyzers | Arithmetic, comparison, logical and bitwise opcodes, boolean branches, boolean, number and string constants, arrays, variables, all on IL |
| mutate.net, Blazor | 13 more ids by default, 4 more with `strong` (preview7) | Event handlers and modifiers, `@bind`, component parameters, child content, `@ref`, output, dynamic attributes, `EventCallback`, `StateHasChanged`, `ShouldRender`; opt-in: static markup and attributes, `@key`, `@rendermode` |
| mutate.net, Razor Pages and MVC views | 11 more ids by default, 3 more with `strong` (after preview7) | Output, raw HTML, dynamic attributes, partial views, sections, tag helpers and their attributes, redirects, errors and route values of page handlers; opt-in: static text and attributes, output without encoding |
| mutate.net, F# | 185 ids by default (preview7; 30 in preview6), 223 with `--mutator-profile all`; 243 and 284 after preview7 | The C# set where F# has the syntax: arith, rel, eq, logic, bit, unary, conditional, bool, null (options), pattern, string (25), math (51), linq (43, the `List`, `Seq`, `Array` and `Set` functions included), regex (14), number, collection, initializer, statement, block, checked, async (ConfigureAwait, WhenAll ↔ WhenAny), parallel (loops) |
| Sabota 0.5.2 (F#) | 9 categories | Arithmetic, boolean, conditional, control flow, equality, option, relational boundary and reversal, return list value, plus custom union-case swaps |
| mutate.net, JS/TS | 130 ids in 21 groups (72 in preview5) | arith, rel, eq, logic, bool, unary, update, bit, assign, cond, string, array, object, optional, method, statement, block, arrow, regex (14), store (13), rx (45) |
| StrykerJS 10.2.0 | 18 | Arithmetic, array declaration, arrow function, assignment, bitwise, block statement, boolean literal, conditional expression, empty expression, equality, logical, method expression, object literal, optional chaining, regex, string literal, unary, update |

Mutants each tool made on `tests/fixtures/Calculator`: stryker-netx with `--mutation-profile All` 177 (27 of them
compile errors, 14 timeouts, none of which count as mutants in mutate.net), FrameShift 45, mutate.net 29, Stryker.NET 26, stryker-netx by default 26, Walker 5.

## What failed, and why

- **FrameShift on Mutate.Core:** all 746 mutants failed to build. It compiles the files it is given without
  running source generators, so the System.Text.Json contexts in `MutationReport.cs` and `ResultCache.cs` have no
  generated half (CS0534).
- **stryker-netx on Mutate.Core:** "Internal error due to compile error". Its workspace did not resolve the
  System.IO.Hashing package, so `XxHash128` was missing before any mutation was placed.
- **stryker-netx and Walker on MTP projects:** neither can run Microsoft.Testing.Platform test projects, which is
  what both C# projects measured here and the xUnit v3 templates use. Walker passes `--logger trx`, which MTP rejects.
- **Walker `--isolate` on Mutate.Core:** "Unevaluated build expressions cannot be isolated", because of the
  repository's `Directory.Build.props`. It ran without isolation.
- **StrykerRunner on Linux:** found no source project until the test project's `ProjectReference` used `/`.
- **Faultify:** `PlatformNotSupportedException: Named maps are not supported`. It targets .NET Core 3.1.

## What mutate.net could adopt

Ranked by value for mutate.net's users against the work it takes. Effort is S (a day or less), M (a few days)
or L (a week or more). Each idea is described as it stood when it was proposed, so "today" is before it was adopted. The Status
column says where each one went in [the release plan](release-plan.md).

| Rank | Idea | From | Value | Effort | Status |
| ---: | --- | --- | --- | --- | --- |
| 1 | **Hit limit for endless loops.** Count how often each mutant's switch runs during a test, compare with the dry run, and end the test once a mutant runs, say, 100× more, reporting it at once (since preview7 as a hit limit of its own, not as a timeout). Cuts the 5 s wait per endless loop that made mutate.net slower than StrykerJS here. The runtime switches in every language module could count hits. | StrykerJS (`hitLimit`) | High | M | Done in preview5 |
| 2 | **Score thresholds and a failing exit code.** `thresholds: { high, low, break }` and `--break-at`, so CI fails below a score. The Stryker config migration drops these today. | Stryker.NET, StrykerJS, Walker | High | S | Done in preview5 |
| 3 | **Write the mutation-testing-report-schema JSON** as another reporter. Opens the Stryker dashboard, the mutation-testing-elements HTML report, stryker-agent, StrykerRunner merging and Penghou to mutate.net reports with no extra work. | Stryker.NET, StrykerJS, stryker-agent | High | S | Done in preview5 |
| 4 | **Regex mutators for JavaScript/TypeScript.** The C# side has 14 `regex.*` mutators; regex literals and `new RegExp("...")` in JS get none. The README says the JS set covers StrykerJS, which has a regex mutator. | StrykerJS | High | S to M | Done in preview5 |
| 5 | **Solution-wide runs.** `--solution Bank.slnx` mutates every non-test project, finds each one's tests, shares test hosts, and writes one merged report. | Stryker.NET, stryker-netx, StrykerRunner | High | M | Done in preview5 |
| 6 | **Agent- and CI-friendly output.** A short JSON summary on stdout (`--format json`), stable exit codes (passed, survivors, infrastructure error, incomplete), a GitHub Actions job-summary reporter, and query commands over a report (`dotnet mutate report survivors`, `mutant <id>`). | Walker, FrameShift, stryker-agent | Medium | S to M | Done in preview6 |
| 7 | **Mutant and time budgets.** `--max-mutants` and `--time-budget`, picking mutants spread across files, and reporting the run as incomplete when the budget ends. Useful for pull-request checks next to `--since`. | Walker | Medium | S | Done in preview6 |
| 8 | **Ignore or flag static mutants** (mutants in initializers that every test reaches once and that need a fresh process). | StrykerJS (`ignoreStatic`) | Medium | S | Done in preview6 |
| 9 | **Equivalent-mutant filters.** Skip mutants that cannot change behaviour, such as `x * 1`, `x / 1`, `!!b`, a boundary change on a value that is always an exact match, and mutants Roslyn's semantic model proves identical. Raises the score's meaning and saves test time. | stryker-netx | Medium | M | Done in preview6 |
| 10 | **Opt-in stronger mutators behind a profile.** For example `--mutators stronger`: constant replacement, the full relational matrix, switch-arm deletion, `with`-expression removal, `DateTime` add sign, `StringComparison`/`CultureInfo`/format-provider arguments, optional-argument removal, type-driven return values, exception swap. | stryker-netx, FrameShift | Medium | M | Done in preview6 |
| 11 | **TypeScript checker for JS/TS.** Type-check each mutant and report the ones that cannot compile as compile errors instead of counting them as killed. | StrykerJS checker plugins | Medium | M | Done in preview6 |
| 12 | **Kill confirmation.** Rerun the failing tests of a killed mutant on the original code to catch flaky tests that would inflate the score. | Walker (`--confirm-kills`) | Low to medium | S | Done in preview7 |
| 13 | **F# support** as another language module. | Sabota | Medium for F# teams | L | Done in preview6; as many mutators as C# where F# has the syntax in preview7 |
| 14 | **Suggest a test for a survivor** with an LLM, as an opt-in step after the run. | JitTest | Low to medium | L | Done in preview7 |
| 15 | **Cheaper test requests.** Run the tests of a mutant without a round trip per request, by calling the test framework inside the test process. | Mutato | High | L | Done another way for preview8: the requests stay, and cost less |
| 16 | **Isolation audit.** Test a share of the mutants again under other conditions and report changed verdicts. | Mutato (`--audit-percent`) | Medium | M | Done for preview9: [`--audit`](audit.md) |
| 17 | **MCP server**, so that coding agents start runs and read survivors. | Mutato (`mutato mcp`) | Medium | M | Planned for preview10 |

Not worth adopting: a recompile or `dotnet build` per mutant (FrameShift, Walker) is what makes them 10 to 50×
slower per mutant than schemata; IL-level mutation (Faultify) cannot show the mutant as source and breaks on
newer compilers (mutate.net's own IL mutation, added in preview5, is limited to code with no source, such as generator output, and maps each mutant to its file and line through the PDB); evidence sealing (Penghou) serves audits more than developers.
