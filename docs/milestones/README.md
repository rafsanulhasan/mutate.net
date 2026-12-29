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
| [Preview 8](#preview-8) | Java, C, C++, PHP and assembly, Playwright.NET, projects and live runs in the dashboard, faster .NET runs, WASM, bytecode and machine code | done, released 2026-12-27 |
| [Preview 9](#preview-9) | Verdicts you can trust, and speed; then the score, options, settings and report format are frozen | in progress |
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

Status: done. Released on 2026-12-27 as `1.0.0-preview8`. See [the release notes](../release-notes/1.0.0-preview8.md). The new languages and everything below source level are experimental.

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
| .NET runs faster than Mutato | Cheaper test requests, tests compiled ahead of time and more test processes ([what changed](../performance.md#what-mutato-shows)). Faster than Mutato on [five of six runs](../benchmarks.md#next-to-mutato), where preview7 was on one. | done; Mutato still leads on fast unit tests and on mutate.net's own code |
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

Status: in progress. Preview 9 is about stability and performance: it fixes what is unstable, makes runs faster and closes the gaps in the mutants that were
found so far. The only new features are `--audit`, ways to leave code out of the mutation, and line ranges in `--mutate`.

The work has six milestones. Whatever changes a verdict, the score or the mutants comes before the benchmarks, or they would have to run twice. There are
no dates, because 9.5 depends on causes that are not known yet.

| Milestone | What it covers | Items | Status |
| --- | --- | --- | --- |
| [9.1 Runs that end well](#91-runs-that-end-well) | Stopped, crowded and wrongly started runs | 10, part of 4 | done, except a search on a Mac |
| [9.2 Verdicts to trust](#92-verdicts-to-trust) | No stale or wrong verdicts, and a way to check | 1, 2, 3, 5, 6 | done |
| [9.3 One score rule](#93-one-score-rule) | What a timeout and a hit limit count as | | planned, after 9.2 |
| [9.4 Mutants and settings](#94-mutants-and-settings) | The last mutants and settings before the freeze | 13, 14 | planned, after 9.3 |
| [9.5 Speed and memory](#95-speed-and-memory) | Vitest, small C# projects on Windows, loading large projects | 7, 11 | planned, after 9.2, beside 9.3 and 9.4 |
| [9.6 Proof and freeze](#96-proof-and-freeze) | Real projects, all benchmarks, then the freeze | 4, 8, 9, 12 | planned, last |

Also in Preview 9, outside the six milestones:

| What | What it adds | Status |
| --- | --- | --- |
| [Code coverage without hidden gaps](../code-coverage.md#two-gaps-that-other-tools-hide) | A lambda that never ran is shown as not covered, in every language whose tool can tell. An `if` without `else` whose condition was only ever true is shown as half covered. | done, merged ([PR 144](https://github.com/rafsanulhasan/mutate.net/pull/144)) |

The items:

| # | Item | What it adds |
| ---: | --- | --- |
| 1 | Same verdicts after the .NET speed work | Proof that the faster runs of preview 8 judge every mutant as before. |
| 2 | Bank score against Stryker.NET | An explanation, mutant by mutant, of why the two tools score the Bank sample differently. |
| 3 | No stale verdicts | A mutant is tested again when code its tests reach, a package, the SDK or a build setting has changed ([when a verdict is reused](../incremental.md#when-a-verdict-is-reused)). Rust verdicts are reused too. |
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

### 9.1 Runs that end well

The search of item 10 found these gaps in preview 8, on the Calculator and the Bank on Linux. The first is fixed in 9.2, the change between runs in 9.3 and
the others here:

- A changed test helper leaves old verdicts in place.
- A run that is stopped with Ctrl+C loses all its verdicts, and one that is ended from outside leaves its work folder behind.
- Two runs that write to the same folder crash.
- `--mutate` with a pattern that matches no file ends as a success, also with `--break-at`.
- An unknown name in `--exclude-mutator` is ignored without a word.
- `--since` compares with the tip of the other branch instead of the commit where the two parted.
- The number of mutants changes a little between runs, because a mutant can be killed in one and reach the hit limit in the next.
- With 1.5 GB of memory or less, the system ends the Bank run without a message.
- `--no-test` on several projects fails when the solution was never built.

The same cases are tried in the other languages, and a few real projects run at fixed revisions, to find crashes early.

What came of it:

- Everything in the list above but the first and the change between runs is fixed. See [a run that is stopped](../budgets.md#a-run-that-is-stopped),
  [little memory](../performance.md#little-memory) and [`--since`](../incremental.md#relation-to-the-result-cache).
- Stopping, killing, two runs at once and patterns that match nothing behave the same on the Calculator in C#, F#, TypeScript, Rust, Go, Python, Java, C, C++
  and PHP. This found one more gap: after `kill -9`, a test that a mutant made loop went on for ever. On Linux it now ends by itself.
- The tests pass on Windows too. The signals themselves are sent by a test on Linux; on Windows, Ctrl+C, Ctrl+Break, a closed window and a kill were tried by
  hand on the Calculator. This found that Ctrl+Break ended a run without saving anything, which is fixed.
- Four packages from their registries ran to the end: `github.com/google/uuid` 1.6.0 (Go, 188 mutants), `semver` 1.0.23 (Rust, 363), and `inflection` 0.5.1 and
  `semver` 3.0.2 (Python, 692 and 1,069). The Rust one found a bug, now fixed: a `match` whose `_` arm is behind `#[cfg]` did not compile once mutated.

Done when:

- Every gap fixed here has an automated test that passes on Linux and Windows.
- A stopped run keeps the verdicts it reached and leaves no files behind.
- With 1 GB of memory, the Bank run finishes or stops with a clear message.

### 9.2 Verdicts to trust

What came of it:

- **Reusing verdicts stays on by default.** After every kind of change listed below, a run that reuses verdicts gave the same ones as `--force`. That was tried
  in C#, F#, JavaScript, Rust, Go, Python, Java, C and PHP. In C# and F# an edit tests again only the mutants whose tests can reach it; in the other languages any
  edit in the project tests every mutant again, which is safe but slower. See [when a verdict is reused](../incremental.md#when-a-verdict-is-reused).
- **The faster runs of preview 8 judge as before.** With every test in a fresh process, all 604 mutants of the Calculator and 349 of the 3,473 of the Bank's
  `Bank.Application` got the same verdict again ([`--audit`](../audit.md)).
- **Five runs agree.** All 3,473 mutants of `Bank.Application` and all 604 of the Calculator ended the same in each of five runs, but for six of the Calculator that were
  killed in one and reached the hit limit in another. This needed a fixed order in the Bank's month-end test, which had depended on random numbers.
- **The Bank's score against Stryker.NET** is explained [mutant by mutant](../comparison.md#why-the-banks-score-is-81-here-and-76-with-strykernet): the same mutant gets
  the same verdict in 2,417 of 2,430 cases, and the two make different mutants.
- **Edits made by hand** agree in C#, JavaScript, Rust, Go and Python. In C#, one killed and one surviving mutant of every mutator that turned up in 19 projects was
  compared. This found two wrong verdicts, both fixed. In Razor Pages, a form whose only `asp-route-*` attribute was removed kept its `action`. In Blazor, a changed `@rendermode`
  survived, because ASP.NET reads it once per process; `--audit` finds that one as well. The mutants of
  architecture rules (`arch.*`) have no text to put in, so all 15 of the test project were written by hand once; they agree too.

Done when:

- After a change to a helper, a shared file, a test fixture, generated code, a package, the SDK or a build setting, a run that reuses verdicts gives the
  same ones as `--force`. If one of these cases fails, preview 9 reuses verdicts only when asked to.
- A mutant is tested again when mutate.net cannot tell everything its verdict depends on.
- Five runs of the Bank and the Calculator agree mutant by mutant. Killed or hit limit may still differ until 9.3.
- `--audit` finds faults planted on purpose, and none in the samples. Its sample covers every outcome and reused verdicts, and the report names the mutants
  in it.
- Every default C# mutator that the samples or test projects contain has been compared with the same edit made by hand.

### 9.3 One score rule

Timeouts and hit limits count as killed once a second look confirms them. If all tests pass then, the mutant survived. Without a clear answer it is
unconfirmed, and stays outside the score. Today both are left out of the score.

Done when:

- Five runs of the Bank and the Calculator give the same total and the same score.
- A loop that is only longer than before, and passes its tests, is reported as survived.
- Hit limits stored by preview 8 are tested again once, and older reports in the dashboard keep the old rule.
- Reports, docs, dashboard and website state the same rule, and a migration note says what to check for `--break-at`.

### 9.4 Mutants and settings

New are an attribute, comments, blocks and `.editorconfig` levels that decide which mutants run and how much a survivor weighs, a setting for methods whose
calls are ignored, and line ranges in `--mutate`. Code marked `[ExcludeFromCodeCoverage]` is still mutated: that attribute is about coverage, and mutants get
one of their own.

**The attribute** comes with the package `MutateNet.Testing`:

```csharp
[ExcludeFromMutationCoverage]                                        // every mutant in the class
[ExcludeFromMutationCoverage("arith.*", "rel.gt-to-ge")]             // only these, as many as you like
[assembly: ExcludeFromMutationCoverage("string.*", Reason = "...")]  // in the whole project
```

- It goes on an assembly, class, struct, interface, constructor, method, property or event, in C# and F#, and covers everything inside. On one part of a
  partial class it covers all parts. It can be repeated, so that each reason has its own mutants.
- Its constructor takes `params string[]`, and its property `Mutators` is a `HashSet<string>` of them. A method can take `params HashSet<string>` or
  `params List<string>`, but the constructor of an attribute cannot: `[X("a", "b")]` then fails with CS1729.
- It is found by its name, in any namespace, so a project can declare it itself instead of using the package.
- The compiler drops it from the built assembly, so with `PrivateAssets="all"` an application ships neither the attribute nor the package.

**Global suppressions** are the same attribute in one central file, with the `Scope` and `Target` that .NET's `SuppressMessage` has:

```csharp
// MutationSuppressions.cs
[assembly: ExcludeFromMutationCoverage("arith.*", Scope = "type", Target = "~T:Bank.Domain.Money", Reason = "...")]
```

`Scope` is `namespace`, `namespaceanddescendants`, `type` or `member`. A target that does not exist is a warning, because it may exist for another framework.

**Comments and blocks** take one or more names, or none for every mutant:

```csharp
if (amount <= 0m) // mutate-disable-line rel.le-to-lt, rel.le-to-gt -- zero is refused by the caller

// #START MUTATE_DISABLE_LINES arith.*, rel.* -- reason
// #START MUTATE_ENABLE_LINES arith.plus-to-minus
Balance += amount;
// #END MUTATE_ENABLE_LINES
// #END MUTATE_DISABLE_LINES
```

| Form | Covers |
| --- | --- |
| `// mutate-disable-next-line` | the mutants that start on the next line |
| `// mutate-disable-line` | those that start on its own line |
| `// #START MUTATE_DISABLE_LINES` to `// #END MUTATE_DISABLE_LINES` | those that start on the lines between |
| `// #START MUTATE_ENABLE_LINES` to `// #END MUTATE_ENABLE_LINES` | the same, but switches mutants on again inside something wider that is off |
| `#region MUTATE_DISABLE_LINES` or `MUTATE_ENABLE_LINES` to `#endregion` | the same as the two above, in C# and in the C# parts of Razor only |
| `// Stryker disable ...` and `// Stryker restore ...` | what they cover in Stryker, in C# only; Stryker's names are translated |

Blocks can be nested. A block without its end, or two that cross, stops the run and names the line.

Every source language gets them, each in its own comments. All were tried with the real compilers:

| Language | Comment | Today |
| --- | --- | --- |
| C#, JavaScript, TypeScript | `//` or `/* */`; in JSX `{/* */}` | `mutate-disable-next-line` |
| Blazor (`.razor`) and Razor (`.cshtml`) | `@* *@` in markup and after an inline expression; `//` or `@* *@` in `@code` and `@functions` | `mutate-disable-next-line` |
| F#, Go, Java | `//` | nothing |
| Rust | `//` | `#[mutants::skip]` on an item, for all its mutants. It stays |
| Python | `#` | `# pragma: no mutate` on the line, for all its mutants. It stays |
| C, C++ | `//` or `/* */` | nothing |
| PHP | `//` or `#` | nothing |
| Assembly | `#` in x64 `.s`, `//` in `.S` and on Arm64, `;` in NASM | nothing |

- `#START` without the comment stops the compiler in C#, F#, Rust, Go, Java, C, C++, NASM, JavaScript and TypeScript. In Razor markup it compiles, and so do
  `#region` and `//`, but then the text shows up on the page.
- Compiled code (IL, Java bytecode, WebAssembly, LLVM IR and machine code) needs no form of its own. Each of its mutants already has a file and a line in the
  source, from the debug information, so the comments there count for it too. A generated file is the exception, because the next build writes it again: use
  `.editorconfig` for it, or the attribute on your part of a partial class.
- The attribute stays with C# and F#. An annotation for Java and an attribute for PHP can come after 1.0, because blocks do the same. A Python decorator would
  run in production code and make it depend on a package, so there is none.

**Levels in `.editorconfig`** are set for a mutator, a group or all mutators. They go by path, so they work in every language:

```ini
[*.cs]
mutate_mutator.default.severity = warning
mutate_mutator.arith.severity = error
mutate_mutator.arith.mod-to-mul.severity = none
```

| Level | A survivor |
| --- | --- |
| `error` | is an error in the console and on GitHub, and the run ends with exit code 5, as with `--fail-on-survivors`, whatever the score |
| `warning` | is a warning, as today. This is the default |
| `suggestion` | is a note |
| `silent` | is only in the report files |
| `none` | does not exist: the mutant is not tested, and is reported as ignored |

- Only `none` changes the score. `--break-at` still judges the score alone. When both apply, exit code 3 for the score comes before 5, as today.
- A single mutator beats its group, and a group beats `default`. Groups are written without `.*`, because .NET's reader skips a line with a `*` in its key.
- A level does not switch on a mutator that the profile leaves out.

**Which one wins**, from strongest to weakest:

1. What the run leaves out: `--exclude-mutator` and `excludeMutators`. Nothing in the code brings those back.
2. The closest one in the code that names the mutant: its line, the innermost block, method, class, and so on up to the assembly. A global suppression counts
   as if it stood on its target.
3. `.editorconfig`.

**For all of them:**

- A name is a mutator id or a group such as `arith.*`, as in `--exclude-mutator`. An unknown one stops the run before the first test, with the file, the line
  and the nearest name. Today a comment with one has no effect and says nothing. In a Stryker comment it is a warning.
- The mutants stay in the reports as ignored, outside the score, with what left them out and its reason. Today the reason is not shown.
- When one is taken away, its mutants are tested again.

This part comes in three steps, all before the freeze:

1. C#, F#, Razor, Blazor, JavaScript and TypeScript, with the attribute, the levels and the order of which one wins.
2. Python, Rust, Go, Java, C, C++, PHP and assembly. The rules are the same, so each language adds how its comments are found, and its tests.
3. Compiled code, which reads what the first two steps found in the source.

Done when:

- Every form above has tests in each of its languages, with all mutants, with several names and with an unknown name, and the order of which one wins has too.
- Code that Stryker.NET leaves out through its comments or `ignore-methods` is left out here too, and the migration guide says what to do about
  `[ExcludeFromCodeCoverage]`.
- The new mutants of items 13 and 14 have hand-edit tests.
- A test checks that every setting is in the help and the docs, and that what `migrate` writes fits the schema.
- From here on, nothing adds, removes or renames a mutant or a setting.

### 9.5 Speed and memory

The targets are proposals. One that is missed gets a written cause and does not hold up the release.

| What | Preview 8 | Target |
| --- | --- | --- |
| C# Calculator on Windows | 5.1 s | 4.3 s or less |
| TypeScript Calculator, per mutant | 86 ms; StrykerJS 64 ms | no slower than StrykerJS |
| TypeScript Calculator, memory | 5.6 GB; StrykerJS 2.1 GB | clearly less, at no cost in time |
| Bank React module, per mutant | 462 ms; StrykerJS 440 ms | no slower than StrykerJS |
| Loading `Mutate.Cli` | about 5 min | under 1 min |
| `Bank.Application`, all tests | 88 s, 6 GB | no slower, no more memory |

A starting point for a project with slow tests: `PatternMutator.cs` of `Mutate.CSharp`, tested with 1,141 tests, 4 at once on 4 cores of a cloud machine, one
run each on Dec 29. All three ran on the code of 9.1, without the slowest tests, like the runs in
[self-mutation](../self-mutation.md).

| Tool | Time | Killed |
| --- | --- | --- |
| mutate.net, 9.1 | 4 min 11 s | 115 of 115 |
| Mutato 0.9.14 | 8 min 57 s | 68 of 68 |
| Stryker.NET 5.2.0 | 22 min 16 s | 69 of 69 |

mutate.net spends 1 min 46 s of its time finding out which test reaches which code.

### 9.6 Proof and freeze

Done when:

- No known wrong verdict, crash or hang is left.
- The list of real projects says for each: revision, loads, tests found, finishes, same verdicts twice. One command repeats it.
- Every published number comes from the final code, with at least three runs for every tool, or the page says why there are fewer. Time per mutant and one
  comparison with the same number of processes are included.
- Installing, upgrading and removing are tested on Linux and Windows.
- The docs give a support level for every language and say what changed in the score since preview 7.
- The score, the command line, the report format and `mutate.json` are frozen.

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
