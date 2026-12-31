# dotnet-mutate

A fast, cross-platform, polyglot mutation testing tool for **.NET** (C# and F#), **JavaScript/TypeScript**, **Python**, **Go**
and **Rust**.

```shell
dotnet tool install --global dotnet-mutate --prerelease
cd tests/Bank.Application.UnitTests
dotnet mutate
```

## What is mutation testing?

Mutation testing checks your **tests**, not your code. The tool makes many small, deliberate bugs in your code
(each one is a *mutant*): it turns `a + b` into `a - b`, `x > 0` into `x >= 0`, `true` into `false`, or deletes a
statement. Then it runs your tests against every mutant.

- If a test fails, the mutant is **killed**: your tests noticed the bug.
- If every test still passes, the mutant **survived**: that bug could ship and nothing would catch it.

The **mutation score** is the share of mutants your tests kill. Each survivor points at a line and a change your
tests do not pin down, for example a boundary that is never tested (`<` vs `<=`) or a result that is never asserted.

## Why do we need it?

Code coverage only tells you which lines ran during the tests, not whether any test would fail if those lines were
wrong. A test with no assertions gives 100% coverage and catches nothing. Mutation testing measures what coverage
can't: whether your tests would actually **detect** a bug. The reports show both: line, branch and method
coverage next to the mutation score. Use mutation testing to:

- find weak or missing assertions, and untested boundaries and branches;
- decide where new tests pay off most, instead of chasing a coverage number;
- check that tests written by people or by AI assistants really verify behavior;
- keep the bar in CI on the files a pull request changes (`--since main`).

## How to use it

Run it from a test project's folder, or point it at the project to mutate. The names are those of the
[Bank sample](https://github.com/rafsanulhasan/mutate.net/tree/main/samples/Bank/csharp):

```shell
dotnet mutate                                   # test project folder: mutates the project it references
dotnet mutate --project src/Bank.Domain         # or name the project; its test projects are found
dotnet mutate --since main                      # only mutants in files changed since main
dotnet mutate --incremental                     # reuse verdicts from mutate-incremental.json (commit or CI-cache it)
dotnet mutate --solution Bank.slnx              # every C# and F# project of a solution, one report
dotnet mutate --project src/Bank.Domain --project src/Bank.Application  # several projects (globs too); also -t for several test projects
dotnet mutate --test-filter "Category!=Slow"    # run only some tests (dotnet test --filter syntax)
dotnet mutate --break-at 70                     # exit with code 3 when the score is below 70
dotnet mutate --project web/payments            # JavaScript/TypeScript, any StrykerJS test runner
dotnet mutate --project Cargo.toml              # Rust; also go.mod (Go) and pyproject.toml (Python)
dotnet mutate --project pom.xml                 # experimental: Java; also CMakeLists.txt (C, C++) and composer.json (PHP)
```

It writes `.mutate/mutate-report.html` (and JSON, optionally Markdown, PDF and more) and prints the score, the survivors and
where the time went. Every report shows each outcome as a count and a percentage of all mutants, and the score
against the thresholds: `--threshold-high` (default 80), `--threshold-low` (default 60) and `--break-at` (`-b`; a
lower score exits with code 3), or `"thresholds": { "high": 80, "low": 60, "break": 50 }` in `mutate.json`. Settings can live in a `mutate.json` (`dotnet mutate init` writes one), with a part or a file such as `mutate.csharp.json` for each language, in JSON or TOON; the command line wins. See [settings files](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/configuration.md).

```json
{
  "project": "src/Bank.Application/Bank.Application.csproj",
  "mutate": ["**/*.cs", "!Statements/**"],
  "excludeMutators": ["string.*"],
  "reporters": ["json", "html", "markdown"]
}
```

Leave out a mutant that is not worth a test with a comment, in every language, and say why. This is from the [Bank](https://github.com/rafsanulhasan/mutate.net/blob/main/samples/Bank)'s `Money`:

```csharp
public Money Abs() => Amount < 0m ? Negate() : this; // mutate-disable-line rel.lt-to-le -- the negative of 0 is 0
```

There are also blocks of lines, the attribute `[ExcludeFromMutationCoverage]` for C# and F#, levels in `.editorconfig` and `--ignore-method`. In `.editorconfig`,
`mutate_mutator.arith.severity = error` makes the run fail when such a mutant survives. Code marked `[ExcludeFromCodeCoverage]` is still mutated.
[docs/leaving-mutants-out.md](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/leaving-mutants-out.md) has all of it, and says which one wins.

`dotnet mutate --help` lists every option; `dotnet mutate list-mutators` lists the mutators.

**Requirements:** the .NET 10 or 11 SDK. C# and F# test projects run on Microsoft.Testing.Platform
(xUnit v3, MSTest, NUnit, TUnit) or VSTest (xUnit v2, NUnit, MSTest; Microsoft.NET.Test.Sdk 17+). JavaScript needs Node.js 22.12+ with Vitest 5+, Jest 30+, Mocha 8.2+, Jasmine 4+,
Karma, Cucumber 9+, Tap or any test command; Go 1.24+; Python 3.10+ with
pytest; Rust needs cargo; Java a JDK 11+ with Maven or Gradle; C and C++ need CMake 3.15+ with CTest; PHP 8.1+ with PHPUnit 9+.

## Features

- **Fast by design:** every mutant is compiled into one build (mutant schemata) and switched on at run time; each
  mutant runs only the tests that reach it, in warm Microsoft.Testing.Platform or VSTest hosts (or warm JavaScript
  and pytest workers).
- **One tool for many languages:** C#, F#, JavaScript/TypeScript (Vitest, Jest, Mocha, Jasmine, Karma, Cucumber, Tap or
  any test command), Rust (cargo), Go (go test) and
  [Python (pytest)](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/python.md), with the same options, config file and reports. **Experimental:** Java (Maven or Gradle, JUnit or TestNG), C and C++
  (CMake and CTest) and PHP (PHPUnit).
- **Fast on large solutions too:** one test host per core, raised when hosts wait on I/O, and covering tests run
  fastest first in stages, so a kill doesn't wait for slow tests. `--timings` shows where a run spends its time.
  On a banking-style solution with slow end-to-end tests: 183 s against Stryker.NET's 974 s.
- **Endless loops stop at once:** a hit limit ends a test as soon as a mutant runs far more often than in the
  coverage pass, in every language, instead of waiting out the timeout (`--hit-limit-factor`). The timeout stays for deadlocks and
  awaits that never complete. `--loop-detection both|hit-limit|timeout` picks what to use.
- **No guessed kills:** a mutant that a limit stopped is tested again with higher limits. Stopped again, it counts as killed; when the tests pass, it survived;
  without a clear answer it is unconfirmed and outside the score.
- **Incremental runs:** results are cached and reused while nothing they depend on has changed, helpers, packages and settings included; `--since main`
  limits a run to what a branch changed; `--incremental` keeps the verdicts in a portable
  `mutate-incremental.json` that CI and fresh clones reuse (`--force` retests everything).
- **Solution-wide runs:** `--solution Bank.slnx` (with `--project-filter`) mutates every C# and F# project of a solution with
  one build and one shared pool of test hosts, and writes one report.
- **Several projects and test projects:** `--project` and `--test-project` can be repeated and take globs, in any mix of languages. One
  test project can test several assemblies, and several can test one.
- **Choose the tests:** `--test-filter` takes `dotnet test --filter` syntax (`FullyQualifiedName~Savings`,
  `Category=Fast`, ...) and means the same for xUnit, MSTest, NUnit and TUnit. Large suites run their coverage
  pass in batches, with progress.
- **Score thresholds:** `--threshold-high`, `--threshold-low` and `--break-at`, shown in every report with each
  outcome as a count and a percentage (killed % against survived %, and the rest). A score below `--break-at`
  exits with code 3.
- **For agents and CI:** `--format json` prints one JSON summary on stdout, the `github` reporter writes a job
  summary and annotates survivors, `report survivors` / `report mutant <id>` query a report, and exit codes are
  stable (3 score below `--break-at`, 4 incomplete, 5 survivors with `--fail-on-survivors`).
- **Kill confirmation:** `--confirm-kills` reruns each killing test on the original code, so a flaky test's kill
  doesn't count: confirmed kills are marked in the report and flaky tests are named.
- **A check of the verdicts:** `--audit 5` tests 5% of the mutants again with every test in a fresh process and reports any difference.
- **Suggested tests for survivors:** `report suggest-tests` asks Claude for a test that kills each surviving mutant,
  in the style of your existing tests, and writes the drafts to `.mutate/suggested-tests.md`. Opt-in, with
  `--dry-run` to see what would be sent.
- **Budgets:** `--max-mutants` and `--time-budget` test a spread sample of mutants and report the run as incomplete.
- **Stronger mutators and Stryker.NET levels:** `--mutator-profile strong|all` adds 44 opt-in C# mutators (41 for F#) (full
  relational matrix, constants, switch arms, `with`, date/time, culture and `StringComparison`, optional arguments,
  return values, exceptions); `--mutation-level Basic|Standard|Advanced|Complete` picks mutators as Stryker.NET does.
- **FsCheck and CsCheck tests:** the same generated inputs in every run, so verdicts don't change by chance
  (`--property-seed`), and 17 mutators that turn on for the kinds of tests a project has: model-based, metamorphic,
  specification, parallel, equality, regression and performance tests.
- **Playwright tests (C#):** nine mutators that only a browser notices (hidden element, disabled button, broken link, an error
  that answers 200) turn on for projects with Playwright for .NET tests, and Playwright waits 5 s instead of 30 for what a mutant
  took away (`--playwright-timeout-ms`).
- **Fewer useless mutants:** 11 equivalent-mutant filters drop C# mutants that cannot change behaviour; static
  mutants (code that runs once per process) are flagged and run in a fresh process, or skipped with
  `--ignore-static`; `--ts-checker` turns JS/TS mutants that don't type-check into compile errors.
- **Reports:** HTML, JSON, Markdown, Stryker's mutation-testing-report-schema (`--reporter stryker`), which
  Stryker's HTML report and other tools read, TOON (`toon`, a compact report for language models) and PDF (`pdf`).
- **Own dashboard:** a self-hosted ASP.NET Core app (`src/Mutate.Dashboard`, SQLite; a Windows,
  systemd or launchd service, or a container) keeps every
  report per project and branch, charts the score over time and serves README badges; `--reporter dashboard`
  uploads a run.
- **IL mutation for generated code:** `--il generated` also mutates source-generator output (System.Text.Json
  contexts, `[GeneratedRegex]`, your own generators) in the compiled assembly with Mono.Cecil, behind the same
  switches as source mutants.
- **Architecture tests:** tests that use NetArchTest or ArchUnitNET are found on their own and get mutants that break
  one design rule each (a layer uses the one above it, a sealed class is unsealed), so a missing rule shows as a survivor.
- **Blazor components:** `.razor` files are mutated, C# and markup, with mutators for event handlers, `@bind`,
  component parameters, output and rendering, and tested with bUnit.
- **Razor Pages and MVC views:** `.cshtml` files are mutated, C# and markup, with mutators for output, partial views, sections,
  tag helpers and the answers of page handlers.
- **Reactive code:** mutators for Rx.NET, R3, RxJS, ReactiveUI and the reactive libraries of the other languages: how streams are
  combined, timed, shared and ended, and what happens to errors.
- **Stryker.NET configs run as they are** (see below), and `migrate` converts them to `mutate.json`.
- **Reviewable suppressions** in every language, with `// mutate-disable-line <mutators> -- reason`, blocks, an attribute for C# and F#, and levels in `.editorconfig`.

## Mutators

`dotnet mutate list-mutators` lists them all, with each one's profile and mutation level (`--language fsharp`,
`javascript`, `rust`, `go`, `python`, `java`, `cpp` or `php` for the others). 22 of them are common to every source language: arithmetic,
relational, equality, logical, bitwise and negation swaps. The full lists are in
[mutators.md](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/mutators.md).

| Language | Mutators | Groups |
| --- | ---: | --- |
| C# | 298 | arithmetic, relational, equality, logical, bitwise, assignment, unary, boolean, conditions, null-coalescing, patterns, strings (25), math (51), LINQ (43), regex (14), initializers and collection expressions, statements, blocks, `checked`, async (`ConfigureAwait`, `Task.WhenAll` ↔ `Task.WhenAny`), parallel loops, Playwright calls (6), Fluxor stores (6), streams of Rx.NET and R3 (48), ReactiveUI (7) |
| C#, Blazor | 17 | event handlers and modifiers, `@bind`, component parameters, child content, `@ref`, output, attributes, `EventCallback`, `StateHasChanged`, `ShouldRender`; static markup, `@key` and `@rendermode` are opt-in |
| C#, Razor Pages and MVC views | 14 | output, encoding, attributes, partial views, sections, tag helpers, redirects, errors and route values of page handlers; static text, plain attributes and unencoded output are opt-in |
| C#, opt-in | 44 | full relational matrix, constants (`0` ↔ `1`, `n` → `0`, `n + 1`, `-n`), switch arm and section removal, `with` removal, date/time sign, `StringComparison` and culture, optional and format-provider arguments, type-driven return values, exception swap, schedulers of streams |
| C#, for FsCheck and CsCheck tests | 17 | swapped arguments and operands, the other end of a list, statement order, wrong state, removed locks and atomic operations, `Equals` and `GetHashCode`, rounding, slower loops |
| C#, for Playwright tests | 9 | hidden elements, disabled controls, lost roles, labels, links, failed and hidden HTTP errors, redirects, `RequireAuthorization` |
| C#, for architecture tests | 13 | dependencies between layers, projects and packages, `sealed`, `internal`, names, namespaces, immutability, attributes (6 by default, 7 with the `strong` profile) |
| C#, IL (`--il`) | 37 | arithmetic, comparisons, branches, bitwise and constants, on the compiled IL |
| F# | 243 | the C# groups whose syntax F# has: arithmetic, relational, equality, logical, bitwise, unary, boolean, conditions, options, patterns, strings (25), math (51), collection functions and LINQ (43), regex (14), list and array literals, statements, blocks, `Checked`, async (`ConfigureAwait`, `Task.WhenAll` ↔ `Task.WhenAny`), parallel loops, Fluxor and Elmish (6), streams of System.Reactive (48) |
| F#, opt-in | 41 | as for C#: relational matrix, constants, match arms, `with`, dates, comparisons and culture, optional arguments, return values, exceptions, schedulers of streams |
| JavaScript/TypeScript | 130 | arithmetic, relational, equality, logical, bitwise, assignment, unary and update, conditions, literals (strings, arrays, objects), method calls (`some` ↔ `every`, `filter(f)` → receiver, ...), optional chaining, arrow functions, statements, blocks, regex (14), stores: Redux, NgRx, redux-saga (13), RxJS (45) |
| Rust | 72 | function bodies replaced by a value of the return type, arithmetic, relational, equality, logical, bitwise and compound-assignment operators, unary, boolean, match arms and guards, Yew reducers, streams of rxrust and futures (13) |
| Go | 78 | arithmetic, relational, equality, logical and bitwise operators, unary, increment and decrement, compound assignments, `break` → `continue`, Bubble Tea updates and commands, streams of RxGo and ro (36) |
| Python | 123 | arithmetic and bitwise, comparison (`is`, `in`), logic and unary, literals, call arguments, string methods, assignments, augmented assignments, `break`/`continue`, `case`, `lambda`, RxPY (44) |
| Java (experimental) | 99 | the common operators, compound assignments, conditions, return values, removed calls, `break` ↔ `continue`, `BigDecimal` and `BigInteger` arithmetic, RxJava and Reactor (42); 28 more for compiled classes with `--bytecode` |
| C and C++ (experimental) | 51 | the common operators, compound assignments, conditions, return values, removed calls, `break` ↔ `continue` |
| PHP (experimental) | 101 | as for Java, and `===`, `??`, `.`, casts, integers, `foreach`, `throw`, functions such as `trim(x)` → `x`, RxPHP (36) |

Some C# examples: `a + b` → `a - b`, `x > 0` → `x >= 0` and `x <= 0`, `if (ok)` → `if (true)` / `if (false)`,
`a ?? b` → `a`, `xs.First()` → `xs.Last()` and `FirstOrDefault()`, `Math.Floor` → `Math.Ceiling`, `[1, 2]` → `[]`,
`"text"` → `""`, `@"^\d+$"` → `@"\d+$"`, a removed call or `return;`, an emptied method body.

## Migrating from Stryker.NET

**1. Run your Stryker config as it is.** Run `dotnet mutate` where you ran `dotnet stryker` (usually the test
project's folder). With no `mutate.json` there, `stryker-config.json` is converted in memory for the run: no file is
written, and the run lists every setting it dropped. In a folder whose only project is a test project, the project
it references is mutated, as in Stryker. Focused configs work with Stryker's `-f` / `--config-file` (or `-c`):

```shell
cd tests/Bank.Application.UnitTests
dotnet mutate
dotnet mutate -f stryker-config.payments.json
```

**2. Convert for good.** `migrate` writes a `mutate.json` per Stryker file, rewrites paths for the target folder and
never changes the Stryker files:

```shell
dotnet mutate migrate                                                      # -> mutate.json
dotnet mutate migrate --source stryker-config.payments.json --target ../mutate/payments.json
dotnet mutate migrate --source "stryker-config.*.json" --target ../mutate  # mutate.payments.json, ...
dotnet mutate --config ../mutate/mutate.payments.json
```

`--source` takes a file, a folder or a `*` pattern and can be repeated; `--target` is a file for one source or a
folder for many (default: beside each source); `--force` overwrites.

**3. How settings map.**

| Stryker.NET | mutate.json |
| --- | --- |
| `project` | `project` (found among the test projects' references) |
| `test-projects` | `testProjects` |
| `mutate` | `mutate` (same globs; `{10..20}` line spans are dropped) |
| `ignore-mutations` | `excludeMutators` (`Arithmetic` → `arith.*`, `String` → string literals, `linq.FirstOrDefault` → that method, ...) |
| `reporters` | `reporters` (`html`, `markdown`; `json` becomes `json` and `stryker`) |
| `concurrency` | `concurrency` |
| `additional-timeout` | `timeoutMs` |
| `configuration`, `target-framework` | `msBuildProperties` |
| `since.target` | `since` |
| `thresholds`, `break-at` | `thresholds` (`high`, `low`, `break`) |
| `test-case-filter` | `testFilter` |
| `baseline` | `incremental` |
| `mutation-level` | `mutationLevel` (same levels) |
| `ignore-methods` | `ignoreMethods` |

**4. Not carried over** (each is listed when it is dropped): the settings of Stryker's dashboard. mutate.net uploads to its
own [dashboard](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/dashboard.md), which you host yourself:
use `--reporter dashboard` and `--dashboard-url`. `coverage-analysis` is not needed: per-test coverage is always on.
Reports go to `.mutate` instead of `StrykerOutput`. `// Stryker disable` comments work as they are. `[ExcludeFromCodeCoverage]` does not leave mutants out
here: put `[ExcludeFromMutationCoverage]` from MutateNet.Testing beside it.

The full guide, with every mutator name, is in
[docs/migrating-from-stryker.md](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/migrating-from-stryker.md).

## Why mutate.net instead of Stryker and the others?

Stryker.NET and StrykerJS are mature and widely used, and have a much longer track record. Stryker's dashboard is a public service that its
team runs; mutate.net has its own dashboard, with score history and badges, that you host yourself. mutate.net is built
for speed and for one tool across languages:

- **All mutants in one build.** Every mutant is compiled into the code at once (mutant schemata) and switched on at
  run time, so the project is built once, not once per mutant.
- **Only the tests that matter.** It records which tests reach each mutant and runs only those.
- **Warm test hosts.** Tests run in long-lived Microsoft.Testing.Platform or VSTest hosts (or warm JavaScript and pytest
  workers) instead of a new process per mutant.
- **Incremental runs.** Results are cached and reused when nothing they depend on has changed; `--since`
  limits a run to what a branch changed, and `--incremental` keeps the results in a portable file that CI and
  fresh clones reuse.
- **One tool, six languages,** with the same options, config file and report.

Whole runs on the same machine (Intel i7-11700K, Windows 11), median of 5 runs, each tool with its defaults, except that
cargo-mutants ran with 8 jobs instead of one:

| Project | mutate.net | Other tool |
| --- | ---: | ---: |
| C#, Calculator sample | 6.5 s, 29 mutants | Stryker.NET 5.2.0: 10.1 s, 26 mutants |
| TypeScript on Jest | 9.6 s | StrykerJS 10.2.0: 13.9 s |
| TypeScript on Vitest | 8.0 s | StrykerJS 10.2.0: 8.9 s |
| Rust, rust-calculator sample | 2.2 s | cargo-mutants 27.1.0 (`-j 8`): 22.2 s |
| Go, go-udiff | 88.2 s (87.3 s on Linux) | Gremlins 0.9.2: 812.2 s (90.1 s on Linux; one run each) |

The [two samples](https://github.com/rafsanulhasan/mutate.net/tree/main/samples), a Calculator and a Bank with unit and integration
tests, with the final preview9 code on a 4 vCPU Linux container, medians of three runs (mutants are killed + survived + not covered; timeouts and hit limits count as killed; Mull and Infection do not report those not covered):

| Sample | Other tool | mutate.net | Other tool's time | Speed | Mutants, mutate.net | Other tool | Score, mutate.net |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator, C# | Stryker.NET 5.2.0 | 20.4 s | 4 min 16 s | **12.5×** | 604 | 371 | 98.2% |
| Calculator, C# | Mutato 0.9.15 | 20.4 s | 20.9 s | **1.0×** | 604 | 348 | 98.2% |
| Calculator, F# | Mutato 0.9.15 | 23.9 s | 26.9 s | **1.1×** | 508 | 302 | 96.5% |
| Calculator, TypeScript | StrykerJS 10.2.0 | 33.7 s | 38.6 s | **1.1×** | 721 | 654 | 96.0% |
| Calculator, Rust | cargo-mutants 27.1.0 | 16.4 s | 2 min 24 s | **8.8×** | 396 | 386 | 97.0% |
| Calculator, Go | Gremlins 0.9.2 | 4.1 s | 25.5 s | **6.2×** | 232 | 227 | 96.1% |
| Calculator, Python | mutmut 3.10.0 | 20.4 s | 65.7 s | **3.2×** | 806 | 755 | 95.0% |
| Calculator, Java | PIT 1.24.0 | 21.5 s | 20.2 s | **0.9×** | 313 | 268 | 97.1% |
| Calculator, C | Mull 0.40.0 | 3.4 s | 1.2 s | **0.4×** | 457 | 214 | 92.1% |
| Calculator, C++ | Mull 0.40.0 | 33.0 s | 15.2 s | **0.5×** | 385 | 165 | 93.2% |
| Calculator, PHP | Infection 0.35.16 | 10.4 s | 17.7 s | **1.7×** | 613 | 509 | 94.6% |
| Bank, C# `Bank.Application` | Stryker.NET 5.2.0 | 94.9 s | 17 min 1 s | **10.8×** | 3,477 | 2,550 | 81.2% |
| Bank, C# `Bank.Application` | Mutato 0.9.15 | 94.9 s | 94.3 s | **1.0×** | 3,477 | 2,042 | 81.2% |
| Bank, C# `Bank.Domain` | Mutato 0.9.15 | 56.7 s | 50.7 s | **0.9×** | 685 | 441 | 75.0% |
| Bank, F# `Bank.Application` | Mutato 0.9.15 | 74.7 s | 71.3 s | **1.0×** | 2,939 | 1,869 | 82.0% |
| Bank, TypeScript React module | StrykerJS 10.2.0 | 2 min 13 s | 2 min 35 s | **1.2×** | 448 | 368 | 86.2% |
| Bank, Rust | cargo-mutants 27.1.0 | 68.3 s | 16 min 46 s | **14.7×** | 2,204 | 2,017 | 79.8% |
| Bank, Go | Gremlins 0.9.2 | 59.6 s | 2 min 29 s | **2.5×** | 1,692 | 1,648 | 80.1% |
| Bank, Python | mutmut 3.10.0 | 4 min 19 s | 5 min 35 s | **1.3×** | 9,176 | 8,247 | 84.9% |
| Bank, Java | PIT 1.24.0 | 80.4 s | 2 min 37 s | **2.0×** | 2,350 | 1,975 | 82.9% |
| Bank, C | Mull 0.40.0 | 56.5 s | 13 min 33 s | **14.4×** | 3,474 | 1,739 | 78.3% |
| Bank, C++ | Mull 0.40.0 | 5 min 48 s | 7 min 57 s | **1.4×** | 2,511 | 689 | 80.2% |
| Bank, PHP | Infection 0.35.16 | 95.8 s | 4 min 2 s | **2.5×** | 4,760 | 3,836 | 78.2% |

mutate.net starts more test processes by itself when the cores sit idle, for example because tests wait for a database.
`--concurrency` fixes the number.

mutate.net is tested with itself: on its whole solution, 20 projects, its own tests kill 40,509 of 40,726 mutants (99.5%). Of the
other 217, 90 are killed since and 4 are no longer in the code. The [last 123](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/self-mutation.md)
are listed, each with the reason why it is left.

Results differ by machine and project. All numbers, the method and the Linux runs are in the
[benchmarks](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/benchmarks.md).

## Installers without .NET

Besides this package there are installers that need no .NET to run mutate.net: `.exe` and `.msi` for Windows, `.deb` for Debian and Ubuntu,
`.pkg` for macOS, and install scripts for every system. They let you choose languages, test runners and reporters, and can install the
dashboard. The [installation guide](https://github.com/rafsanulhasan/mutate.net/blob/main/build/installers/installation_guide.md)
says which one you need.

**Known limitation:** the macOS `.pkg` files have not been tested on a Mac and are not signed by Apple, so macOS blocks them until you allow
them under System Settings > Privacy & Security. This .NET tool is not affected.

## Links

- Source, issues and full documentation: https://github.com/rafsanulhasan/mutate.net
- Changelog: https://github.com/rafsanulhasan/mutate.net/blob/main/CHANGELOG.md
- Migrating from Stryker.NET: https://github.com/rafsanulhasan/mutate.net/blob/main/docs/migrating-from-stryker.md
- License: MIT
