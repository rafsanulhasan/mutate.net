# Milestones

What each milestone of mutate.net covers and where it stands. Milestones 1 to 9 built the core and the first languages.
Since then each preview release is a milestone; [the release plan](../release-plan.md) has previews 5 to 7 feature by feature.

Status: **done**, **in progress**, **planned**, **to be decided** or **proposed** (suggested, not approved yet).

| Milestone | What it covers | Status |
| --- | --- | --- |
| M1 | Load a C# project, find its mutants and compile them all into one assembly ([measurements](../performance.md)) | done |
| [M2](m2.md) | Run the tests against every mutant | done |
| [M3](m3.md) | Incremental runs and reports | done |
| [M4](m4.md) | JavaScript and TypeScript, with Vitest | done |
| [M5](m5.md) | Jest | done |
| [M6](m6.md) | The JavaScript engine in Rust | done |
| [M7](m7.md) | Rust | done |
| [M8](m8.md) | Go | done |
| [M9](m9.md) | Python | done |
| [Preview 5](../release-plan.md#100-preview5) | Dashboard, IL mutation, incremental file, hit limit, solution-wide runs | done, released 2026-12-21 |
| [Preview 6](../release-plan.md#100-preview6) | F#, agent and CI output, budgets, mutator profiles, speed on large solutions | done, released 2026-12-22 |
| [Preview 7](#preview-7) | VSTest and TUnit, every StrykerJS test runner, Blazor, installers | done, released 2026-12-24 |
| [Preview 8](#preview-8) | Java, C, C++, PHP and assembly, Playwright.NET, projects and live runs in the dashboard, faster .NET runs, WASM, bytecode and machine code | done, released with [these notes](../release-notes/1.0.0-preview8.md) |
| [Preview 9](#preview-9) | Verdicts you can trust, and speed; then the score, options and settings are frozen | planned |
| [Preview 10](#preview-10) | Public beta: feedback from other people's projects | planned |
| [1.0](#10) | The stable release | planned |

## Preview 7

Status: done. Released on 2026-12-24 as `1.0.0-preview7`. See [the release notes](../release-notes/1.0.0-preview7.md).

| Item | Status |
| --- | --- |
| VSTest projects (xUnit v2, NUnit, MSTest) and TUnit projects | done |
| [Every test runner StrykerJS supports](../javascript-test-runners.md) | done |
| [F# mutators level with C#](../fsharp.md) | done |
| Mutators for [Blazor components](../blazor.md), [architecture tests](../architecture-tests.md), and [FsCheck and CsCheck tests](../property-testing.md) | done |
| [Kill confirmation](../kill-confirmation.md) and [suggested tests for survivors](../suggested-tests.md) | done |
| [TOON and PDF reports](../reports.md) | done |
| [Dashboard as a service and container](../dashboard.md) | done; not tested on a Mac |
| [Standalone installers](../installation.md) for Windows, Linux and macOS | done; not tested on a Mac, and not in winget, apt, Homebrew or npm yet |

## Preview 8

Status: done. Released as `1.0.0-preview8`. See [the release notes](../release-notes/1.0.0-preview8.md). The new languages and everything below source level are experimental.

| Item | What it adds | Status |
| --- | --- | --- |
| [Java](../java.md), [C, C++](../c-and-cpp.md) and [PHP](../php.md) | Four more languages on the same core and the same command. Experimental. | done |
| [Assembly](../assembly.md) | Hand-written GNU assembler (x64, Arm64) and NASM (x64) files in CMake projects. Experimental; tried on Linux only. | done |
| [Playwright.NET mutators](../playwright.md) (C#) | Mutants for browser tests written with Playwright.NET, tried on the Calculator and Bank samples. | done |
| [Razor Pages and MVC views](../razor-pages.md) (C#) | `.cshtml` files are mutated, C# and markup, and so are the answers of page handlers. Tried on a new module of the Bank sample. | done |
| [Redux, Fluxor and other stores](../stores.md) | Mutants for reducers, effects, dispatching, middleware and selectors in C#, F#, JavaScript and TypeScript, Rust and Go, tried on new store modules of the Calculator sample. | done |
| [Rx.NET, RxJS, ReactiveUI and other reactive libraries](../reactive.md) | Mutants for streams in C#, F#, JavaScript and TypeScript, Python, Java, PHP, Go and Rust, and for the view models of ReactiveUI. The JavaScript ones were run on 18 runtimes with 15 different engines. | done; RxPHP only tried on source text |
| [MAUI, browser WebAssembly and target frameworks](../platforms.md) (C#, F#) | The framework that the tests load is found and mutated, or several in one report. MAUI apps through tests on the computer; tests inside WebAssembly under Node.js. | done; tests on Android, iOS and Mac devices are not possible yet |
| [Projects in the dashboard](../dashboard.md#add-projects) | Add a project from a folder or any git address: GitHub, GitLab, Bitbucket or self-hosted. The dashboard can also run the mutation tests itself, which stays off until an admin switches it on. | done |
| [Live runs in the dashboard](../dashboard.md#watch-a-run-live) | mutate.net sends results to the dashboard while a run is going, and developers watch it live. Switched on by a command-line option or a setting in the config file. | done |
| Dashboard on Blazor | The dashboard's pages move to Blazor's auto render mode. | done |
| [Mutation at WASM level](../wasm.md) | Mutants placed in compiled WebAssembly (Rust, C and C++), which runs its tests in a built-in runtime. | done |
| [Java bytecode mutation](../java.md#mutating-the-compiled-classes) | Opt-in mutants in compiled classes, for generated code such as Lombok's, and for Kotlin, Scala and Groovy. | done |
| [LLVM IR mutation](../llvm.md) | Opt-in mutants for clang and Rust builds, which also reach C++ templates and headers. | done |
| [Machine code mutation](../native.md) | Opt-in mutants in native programs, for x64 and Arm64 on Linux, Windows and macOS. | done: Linux and macOS on x64 and Arm64, Windows on x64; not tested on a Mac |
| .NET runs faster than Mutato | Cheaper test requests, tests compiled ahead of time and more test processes ([what changed](../performance.md#what-mutato-shows)). Faster than Mutato on [four of six runs](../benchmarks.md#next-to-mutato), where preview7 was on one. | done; Mutato still leads on fast unit tests and on mutate.net's own code |
| [The tests that matter first](../performance.md#the-tests-that-matter-first) (C#, F#) | Runs start with the tests that are likely to kill a mutant, also for mutants that need a fresh process. | done |
| [Sign-in to read the dashboard](../dashboard.md#ask-for-a-sign-in) | Reports and live runs hold source code. With a read key set, every page, the API and live runs need a key or a sign-in. | done |
| [Several projects and test projects in one run](../several-projects.md) | Repeatable `--project` and `--test-project` with globs, `"projects"` in the settings, F# in solution runs, and projects of different languages in one report. | done |
| [Code coverage in the reports](../code-coverage.md) (all languages) | Line, branch and method coverage next to the mutation score, counted as each language's usual tool does. | done |
| Hand-edit tests for the new languages | Proof that a switched-on mutant behaves exactly like the same edit made by hand. | done |
| [How to kill `ConfigureAwait` mutants](../configure-await.md) | xUnit tests that fail when the call is changed, by hand or by mutate.net. The mutants stay in the score, and only a test that checks the caller's context kills them. | done |
| [Mutants of parallel tasks](../parallel-tasks.md) (C#, F#) | `Task.WhenAll` ↔ `Task.WhenAny`, and `Parallel.ForEach` and `Parallel.ForEachAsync` with the first item only, one at a time or with lost exceptions. | done |
| [`MutateNet.Testing`](../configure-await.md#countingcontext) | A small NuGet package for test projects, with the `CountingContext` those tests need. | done, on [NuGet](https://www.nuget.org/packages/MutateNet.Testing) |
| [Settings files](../configuration.md) | Settings for each language, in one `mutate.json` or a file for each, in JSON or in TOON for AI agents. | done |
| [`.runsettings`](../runsettings.md) | C# and F# test projects that depend on the file run as they do in `dotnet test`. Moved here from Preview 9. | done |
| A place for feedback | Issue forms and [GitHub Discussions](https://github.com/rafsanulhasan/mutate.net/discussions), with a [call for testers](../../README.md#help-test-it) on macOS, on ARM64 and with real projects. | done |
| Comparison with Mutato | A benchmark against [Mutato](https://mutato.dev/), and its place in [the comparison](../comparison.md#next-to-mutato-a-new-c-and-f-tool). | done |

## Preview 9

Status: planned. Preview 9 is about stability and performance: it fixes what is unstable, makes runs faster and closes the gaps in the mutants that were
found so far. It adds no other features.

| # | Item | What it adds |
| ---: | --- | --- |
| 1 | Same verdicts after the .NET speed work | Proof that the faster runs of preview 8 judge every mutant as before. |
| 2 | Bank score against Stryker.NET | An explanation, mutant by mutant, of why the two tools score the Bank sample differently. |
| 3 | No stale verdicts | A mutant is tested again when code its tests reach, a package, the SDK or a build setting has changed ([today's limit](../incremental.md)). Rust verdicts are reused too. |
| 4 | Real .NET projects | A list of known open-source projects that says whether mutate.net works on each. |
| 5 | Hand-edit tests for C#, JavaScript, Rust, Go and Python | Proof that a switched-on mutant behaves exactly like the same edit made by hand, as F# has today. |
| 6 | `--audit <percent>` | Tests a share of the mutants again with every test in a fresh process, and reports any difference. |
| 7 | Faster Vitest runs | Closes the gap with StrykerJS on Vitest. |
| 8 | All benchmarks again | At least 3 runs each, with PIT, Infection and Mull next to the new languages. |
| 9 | C# on open-source projects | mutate.net, Mutato and Stryker.NET timed on the five projects Mutato publishes numbers for: Scriban, YamlDotNet, Mapster, Polly and MoreLINQ. The one exception to benchmarking only the Bank and the Calculator. |
| 10 | Check for stability gaps | A search for what can still go wrong: crashes, hangs, runs that end without a report, processes and files left behind, and verdicts that change between runs. What it finds is fixed in preview 9 and listed here. |
| 11 | Small C# projects on Windows | Since [the new test order](../performance.md#the-tests-that-matter-first) the C# Calculator takes 5.1 s there instead of 4.3 s. The cause is not known yet. |
| 12 | All of mutate.net with three tools again | mutate.net, Stryker.NET and Mutato on every project of mutate.net after the speed improvements, with processor time and memory on Windows too. In [the last run](../comparison.md#three-tools-on-mutatenets-own-code) Mutato was faster on every project. |
| 13 | Texts inside patterns (C#) | Mutants for the texts in `is "a" or "b"`, which get none today. mutate.net's own code has 49 of them that Stryker.NET mutates and mutate.net does not. |
| 14 | LINQ on `ImmutableArray` (C#) | The LINQ mutants for calls on an `ImmutableArray`, which have their own methods. mutate.net's own code has 7 such calls. |

Done when no known wrong verdict, crash or hang is left, and the score formula, the command line and `mutate.json` are frozen.

## Preview 10

Status: planned. A public beta: other people use mutate.net on their own projects.

- Bugs are fixed for 1.0. New wishes go to 1.1.
- SARIF and GitLab reports (survivors in GitHub code scanning and GitLab Code Quality) and an MCP server for coding agents, marked beta.
- An experimental part that passes the same tests as the others loses the label. One that does not keeps it in 1.0.

Done when no serious bug is open, and people outside the project have run it on macOS, on ARM64 and on real solutions.

## 1.0

Status: planned. First a release candidate, with fixes only.

- Signed installers, or a clear statement that they are not signed.
- Packages in winget, apt, Homebrew and npm.
- CI passes on Windows, Linux and macOS.
- From then on, a change to the score, the options or the settings needs a new major version.

## After 1.0

- 1.1: editor support through the Mutation Server Protocol, and the best wishes from preview 10.
- Later: a separate worker for test runs started from the dashboard, if people use them.
