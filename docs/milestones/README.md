# Milestones

What each milestone of mutate.net covers and where it stands. Milestones 1 to 9 built the core and the first languages.
Since then each preview release is a milestone; [the release plan](../release-plan.md) has previews 5 to 7 feature by feature.

The newest comes first.

Status: **done**, **in progress**, **not started** (planned for the release that is being made), **planned**, **to be decided** or **proposed** (suggested, not approved yet).

| Milestone | What it covers | Status |
| --- | --- | --- |
| [1.0](#10) | The stable release | planned |
| [Preview 10](#preview-10) | Public beta: feedback from other people's projects | planned |
| [Preview 9](#preview-9) | Verdicts you can trust, and speed; then the score, options, settings and report format are frozen | in progress: 9.1 to 9.5 done, 9.6 in progress |
| [Preview 8](#preview-8) | Java, C, C++, PHP and assembly, Playwright.NET, projects and live runs in the dashboard, faster .NET runs, WASM, bytecode and machine code | done, released 2026-12-27 |
| [Preview 7](#preview-7) | VSTest and TUnit, every StrykerJS test runner, Blazor, installers | done, released 2026-12-24 |
| [Preview 6](../release-plan.md#100-preview6) | F#, agent and CI output, budgets, mutator profiles, speed on large solutions | done, released 2026-12-22 |
| [Preview 5](../release-plan.md#100-preview5) | Dashboard, IL mutation, incremental file, hit limit, solution-wide runs | done, released 2026-12-21 |
| [M9](m9.md) | Python | done |
| [M8](m8.md) | Go | done |
| [M7](m7.md) | Rust | done |
| [M6](m6.md) | The JavaScript engine in Rust | done |
| [M5](m5.md) | Jest | done |
| [M4](m4.md) | JavaScript and TypeScript, with Vitest | done |
| [M3](m3.md) | Incremental runs and reports | done |
| [M2](m2.md) | Run the tests against every mutant | done |
| M1 | Load a C# project, find its mutants and compile them all into one assembly ([measurements](../performance.md)) | done |

## After 1.0

- 1.1: editor support through the Mutation Server Protocol, and the best wishes from preview 10.
- Later: a separate worker for test runs started from the dashboard, if people use them.

## 1.0

Status: planned. First a release candidate, with fixes only.

- Signed installers, or a clear statement that they are not signed.
- Packages in winget, apt, Homebrew and npm.
- CI passes on Windows, Linux and macOS.
- From then on, a change to the score, the options or the settings needs a new major version.

## Preview 10

Status: planned. A public beta: other people use mutate.net on their own projects.

- Bugs are fixed for 1.0. New wishes go to 1.1.
- SARIF and GitLab reports (survivors in GitHub code scanning and GitLab Code Quality) and an MCP server for coding agents, marked beta.
- An experimental part that passes the same tests as the others loses the label. One that does not keeps it in 1.0.

Done when no serious bug is open, and people outside the project have run it on macOS, on ARM64 and on real solutions.

## Preview 9

Status: in progress. 9.1 to 9.5 are done, 9.6 is in progress.

Preview 9 is about stability and performance: it fixes what is unstable, makes runs faster and closes the gaps in the mutants that were
found so far. The only new features are `--audit`, ways to leave code out of the mutation, and line ranges in `--mutate`.

The work has six milestones. Whatever changes a verdict, the score or the mutants comes before the benchmarks, or they would have to run twice. There are
no dates.

| Milestone | What it covers | Items | Status |
| --- | --- | --- | --- |
| [9.1 Runs that end well](#91-runs-that-end-well) | Stopped, crowded and wrongly started runs | 10, part of 4 | done, except a search on a Mac ([PR 140](https://github.com/rafsanulhasan/mutate.net/pull/140), [141](https://github.com/rafsanulhasan/mutate.net/pull/141)) |
| [9.2 Verdicts to trust](#92-verdicts-to-trust) | No stale or wrong verdicts, and a way to check | 1, 2, 3, 5, 6 | done ([PR 145](https://github.com/rafsanulhasan/mutate.net/pull/145)) |
| [9.3 One score rule](#93-one-score-rule) | What a timeout and a hit limit count as | 15 | done ([PR 150](https://github.com/rafsanulhasan/mutate.net/pull/150), [151](https://github.com/rafsanulhasan/mutate.net/pull/151)) |
| [9.4 Mutants and settings](#94-mutants-and-settings) | The last mutants and settings before the freeze | 13, 14, 16 | done ([PR 153](https://github.com/rafsanulhasan/mutate.net/pull/153)) |
| [9.5 Speed and memory](#95-speed-and-memory) | Vitest, small C# projects on Windows, loading large projects | 7, 11 | done, one target missed ([PR 152](https://github.com/rafsanulhasan/mutate.net/pull/152)) |
| [9.6 Proof and freeze](#96-proof-and-freeze) | Real projects, all benchmarks, then the freeze | 4, 8, 9, 12 | in progress ([PR 156](https://github.com/rafsanulhasan/mutate.net/pull/156) to [177](https://github.com/rafsanulhasan/mutate.net/pull/177)), [what is left](#96-proof-and-freeze) |

Also in Preview 9, outside the six milestones:

| What | What it adds | Status |
| --- | --- | --- |
| [Code coverage without hidden gaps](../code-coverage.md#two-gaps-that-other-tools-hide) | A lambda that never ran is shown as not covered, in every language whose tool can tell. An `if` without `else` whose condition was only ever true is shown as half covered. | done, merged ([PR 144](https://github.com/rafsanulhasan/mutate.net/pull/144)) |
| [Faster code coverage in PHP](../performance.md#the-coverage-fixes-of-preview-9) | The fixes above made measuring PHP with Xdebug slower. It is now about 5 times faster than in Preview 8 on the Bank and 12 times on the Calculator. The other languages did not get slower. | done, merged ([PR 148](https://github.com/rafsanulhasan/mutate.net/pull/148)) |
| [Every PHP mutant that Infection makes](../php.md#mutators) | 45 new kinds of mutants, so that none of Infection's default set is missing, and runs that take less time, processor time and memory than Infection's: 107.5 s against 4 min 36 s on the Bank, 14.2 s against 25.1 s on the Calculator. | done, merged ([PR 155](https://github.com/rafsanulhasan/mutate.net/pull/155)) |

The items:

| # | Item | What it adds | Milestone | Status |
| ---: | --- | --- | --- | --- |
| 1 | Same verdicts after the .NET speed work | Proof that the faster runs of preview 8 judge every mutant as before. | 9.2 | done |
| 2 | Bank score against Stryker.NET | An explanation, mutant by mutant, of why the two tools score the Bank sample differently. | 9.2 | done |
| 3 | No stale verdicts | A mutant is tested again when code its tests reach, a package, the SDK or a build setting has changed ([when a verdict is reused](../incremental.md#when-a-verdict-is-reused)). Rust verdicts are reused too. | 9.2 | done |
| 4 | Real .NET projects | [A list of known open-source projects](../real-projects.md) that says whether mutate.net works on each. | 9.1, 9.6 | in progress |
| 5 | Hand-edit tests for C#, JavaScript, Rust, Go and Python | Proof that a switched-on mutant behaves exactly like the same edit made by hand, as F# has today. | 9.2 | done |
| 6 | `--audit <percent>` | Tests a share of the mutants again with every test in a fresh process, and reports any difference. | 9.2 | done |
| 7 | Faster Vitest runs | Closes the gap with StrykerJS on Vitest. | 9.5 | done |
| 8 | All benchmarks again | At least 3 runs each, with PIT, Infection and Mull next to the new languages. | 9.6 | done: [every tool three times](../benchmarks.md#the-two-samples-in-every-language) |
| 9 | C# on open-source projects | mutate.net, Mutato and Stryker.NET timed on the five projects Mutato publishes numbers for: Scriban, YamlDotNet, Mapster, Polly and MoreLINQ. The one exception to benchmarking only the Bank and the Calculator. | 9.6 | in progress |
| 10 | Check for stability gaps | A search for what can still go wrong: crashes, hangs, runs that end without a report, processes and files left behind, and verdicts that change between runs. What it finds is fixed in preview 9 and listed here. | 9.1 | done, except on a Mac |
| 11 | Small C# projects on Windows | Since [the new test order](../performance.md#the-tests-that-matter-first) the C# Calculator takes 5.1 s there instead of 4.3 s. | 9.5 | done: another loss found and fixed, [4.3 s not reached](#95-speed-and-memory) |
| 12 | All of mutate.net with three tools again | mutate.net, Stryker.NET and Mutato on every project of mutate.net after the speed improvements, with processor time and memory on Windows too. In [the last run](../comparison.md#three-tools-on-mutatenets-own-code) Mutato was faster on every project. | 9.6 | in progress |
| 13 | Texts inside patterns (C#) | Mutants for the texts in `is "a" or "b"`, which get none today. mutate.net's own code has 49 of them that Stryker.NET mutates and mutate.net does not. | 9.4 | done |
| 14 | LINQ on `ImmutableArray` (C#) | The LINQ mutants for calls on an `ImmutableArray`, which have their own methods. mutate.net's own code has 7 such calls. | 9.4 | done |
| 15 | [One score rule](#93-one-score-rule) | Timeouts and hit limits count as killed once a second look confirms them. | 9.3 | done |
| 16 | [Ways to leave mutants out](#94-mutants-and-settings) | An attribute, comments, blocks and `.editorconfig` levels, ignored methods, and line ranges in `--mutate`. | 9.4 | done |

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
- **The Bank's score against Stryker.NET** is explained [mutant by mutant](../comparison.md#why-the-banks-score-is-80-here-and-76-with-strykernet): on the whole Bank
  the same mutant gets the same verdict in 2,870 of 2,956 cases, and the two make different mutants.
- **Edits made by hand** agree in C#, JavaScript, Rust, Go and Python. In C#, one killed and one surviving mutant of every mutator was compared in each of 19 projects.
  This found two wrong verdicts, both fixed. In Razor Pages, a form whose only `asp-route-*` attribute was removed kept its `action`. In Blazor, a changed `@rendermode`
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
unconfirmed, and stays outside the score. Up to preview 8 both were left out of the score. How it works, and what to check when you come from preview 8:
[loop-detection.md](../loop-detection.md).

Done when:

- Five runs of the Bank and the Calculator give the same total and the same score.
- A loop that is only longer than before, and passes its tests, is reported as survived.
- Hit limits stored by preview 8 are tested again once, and older reports in the dashboard keep the old rule.
- Reports, docs, dashboard and website state the same rule, and a migration note says what to check for `--break-at`.

The score rule is done:

| Five runs of | Mutants | Killed by a test | Confirmed stops | Survived | No coverage | Score |
| --- | --- | --- | --- | --- | --- | --- |
| Calculator, C# (solution) | 751 | 657 to 662 | 45 to 50 | 44 | 0 | 94.1% |
| Calculator, F# | 508 | 469 to 473 | 21 to 25 | 14 | 0 | 97.2% |
| Calculator, TypeScript | 721 | 624 to 628 | 64 to 68 | 29 | 0 | 96.0% |
| Calculator, Go | 232 | 214 | 9 | 9 | 0 | 96.1% |
| Calculator, Rust | 396 | 368 | 16 | 11 | 1 | 97.0% |
| Calculator, Python | 806 | 753 to 754 | 12 to 13 | 30 | 10 | 95.0% |
| Calculator, PHP | 613 | 563 | 17 | 33 | 0 | 94.6% |
| Bank, C# `Bank.Application` | 3,723 | 2,871 | 2 | 793 | 57 | 77.2% |
| Bank, PHP | 4,760 | 3,710 | 11 | 851 | 188 | 78.2% |

Every single mutant counted the same in all five runs. One that never ends is found by a failing test in one run and by a limit in another, so those two columns move and the score stays the
same. The runs found two faults, both fixed: with little memory left, the last mutants of a C# run could wait forever for a free test process, and one of the Bank's
tests used an id without letters, so an upper-case mutant depended on chance.

The guards for C# and F# came with it: a counter in every loop, and a check of the stack in methods that call themselves, so that a loop without a mutant in it no
longer waits for the time limit. PHP stops such a loop too, by how often the code of the other mutants in it runs. The other languages have no guards.

### 9.4 Mutants and settings

Done. [leaving-mutants-out.md](../leaving-mutants-out.md) says how to use it; below is the design it was built from.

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

| Language | Comment | Before |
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
  and the nearest name. Before, a comment with one had no effect and said nothing. In a Stryker comment it is a warning.
- The mutants stay in the reports as ignored, outside the score, with what left them out and its reason. Before, the reason was not shown.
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

Done on Dec 30. Five of the six targets are met. The figures under "Preview 8" and "Target" come from older runs; the results were measured on other machines, always
beside preview 8 or StrykerJS on the same one.

| What | Preview 8 | Target | Result |
| --- | --- | --- | --- |
| C# Calculator on Windows, its mutants | 5.1 s | 4.3 s or less | **missed:** 5.5 s, and 5.5 s for the code from before the slowdown, side by side |
| TypeScript Calculator, per mutant | 86 ms; StrykerJS 64 ms | no slower than StrykerJS | met: 63 ms; StrykerJS 73 ms |
| TypeScript Calculator, memory | 5.6 GB; StrykerJS 2.1 GB | clearly less, at no cost in time | met: 1.4 GB; StrykerJS 1.9 GB |
| Bank React module, per mutant | 462 ms; StrykerJS 440 ms | no slower than StrykerJS | met: 343 ms; StrykerJS 477 ms |
| Loading `Mutate.Cli` | about 5 min | under 1 min | met: 41 s; preview 8 needs 6 min 48 s there |
| `Bank.Application`, all tests | 88 s, 6 GB | no slower, no more memory | met: 85 s and 3.7 GB; preview 8 84 s and 5.4 GB |

**Why the first one is missed:** the new test order was not the cause. In ten rounds on that PC it cost nothing. The PC is now slower or busier than on the day of the 4.3 s,
so no version reaches it. A real loss on Windows did turn up and is fixed: each new test process had the memory of all others looked up the slow way.
What changed and all figures: [Speed and memory in Preview 9](../performance.md#speed-and-memory-in-preview-9).

What the [second look](#93-one-score-rule) of 9.3 costs was part of this milestone too: 8 s instead of 28 s on the TypeScript Calculator. The C# one hardly gains, 7 s instead of 8 s,
and takes 25 s in all where preview 8 took 16 s. In Python it is still about half of the Calculator's run.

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

Where it stands:

| Part | What | Status |
| --- | --- | --- |
| Freeze | The score, command line, settings, report format and mutator names are [listed, and a test checks each list](../stability.md). The same page has the support level of every language and what changed in the score. | done ([PR 156](https://github.com/rafsanulhasan/mutate.net/pull/156)) |
| Real projects: verdicts | Five open-source projects showed faults that the samples did not: wrong kills, crashes, endless waits, full memory. [What they found](../real-projects.md#what-they-found) is fixed. The last runs showed three more: a crash that hid a kill, a kill by what an earlier test had left behind, and mutants of generated code that changed from run to run. | done ([PR 158](https://github.com/rafsanulhasan/mutate.net/pull/158) to [177](https://github.com/rafsanulhasan/mutate.net/pull/177)) |
| Mutants that depend on threads | One mutant each in Polly and YamlDotNet changed its verdict from run to run. C# and F# now [find both every time](../racing-tests.md). | done ([PR 180](https://github.com/rafsanulhasan/mutate.net/pull/180)) |
| Mutants that never end | A memory limit, a larger stack, and shorter waits: [what Preview 9 made better](../loop-detection.md#what-preview-9-made-better). | done |
| Samples | Every tool three times on the Calculator and the Bank, [in every language](../benchmarks.md#the-two-samples-in-every-language). | done ([PR 169](https://github.com/rafsanulhasan/mutate.net/pull/169)), and all of them again with the final code |
| Speed on large projects | Mutato was 6 to 27 times as fast on the five projects. On the same machine and day they went from 5 to 38 min down to 3 to 23 min, and Mutato is now 2.4 to 13 times as fast; [what changed](../performance.md#large-real-projects). | done ([PR 171](https://github.com/rafsanulhasan/mutate.net/pull/171), [173](https://github.com/rafsanulhasan/mutate.net/pull/173)) |
| Real projects: times | mutate.net, Mutato and Stryker.NET [on the five projects](../comparison.md#three-tools-on-five-open-source-projects), with the final code. | done on Linux; Windows in progress |
| All of mutate.net with three tools | Every project of mutate.net, on Linux and Windows. | in progress |
| Installing | Installing, upgrading and removing on Linux and Windows: [what was tested](../installation.md#what-was-tested). | done |

Done when:

- No known wrong verdict, crash or hang is left.
- The list of real projects says for each: revision, loads, tests found, finishes, same verdicts twice. One command repeats it.
- Every published number comes from the final code, with at least three runs for every tool, or the page says why there are fewer. Time per mutant and one
  comparison with the same number of processes are included.
- Installing, upgrading and removing are tested on Linux and Windows.
- The docs give a support level for every language and say what changed in the score since preview 7.
- The score, the command line, the report format and `mutate.json` are frozen.

## Preview 8

Status: done. Released on 2026-12-27 as `1.0.0-preview8`. See [the release notes](../release-notes/1.0.0-preview8.md). The new languages and everything below source level are experimental.

| # | Item | What it adds | Status |
| ---: | --- | --- | --- |
| 1 | [Java](../java.md), [C, C++](../c-and-cpp.md) and [PHP](../php.md) | Four more languages, with the same command. Experimental. | done |
| 2 | [Assembly](../assembly.md) | GNU assembler (x64, Arm64) and NASM (x64) files in CMake projects. Experimental. | done; tried on Linux only |
| 3 | [Playwright.NET mutators](../playwright.md) | Mutants for browser tests written in C#. | done |
| 4 | [Razor Pages and MVC views](../razor-pages.md) | `.cshtml` files are mutated, C# and markup, and so are the answers of page handlers. | done |
| 5 | [Redux, Fluxor and other stores](../stores.md) | Mutants for reducers, effects, middleware and selectors in C#, F#, JavaScript, TypeScript, Rust and Go. | done |
| 6 | [Rx.NET, RxJS, ReactiveUI and other reactive libraries](../reactive.md) | Mutants for streams in nine languages, and for the view models of ReactiveUI. | done; RxPHP only tried on source text |
| 7 | [MAUI, browser WebAssembly and target frameworks](../platforms.md) | The framework that the tests load is found and mutated, or several in one report. | done; no tests on Android, iOS and Mac devices yet |
| 8 | [Projects in the dashboard](../dashboard.md#add-projects) | Add a project from a folder or any git address. The dashboard can also run the tests, once an admin allows it. | done |
| 9 | [Live runs in the dashboard](../dashboard.md#watch-a-run-live) | Developers watch a run while it is going. | done |
| 10 | Dashboard on Blazor | The pages use Blazor's auto render mode. | done |
| 11 | [Mutation at WASM level](../wasm.md) | Mutants in compiled WebAssembly from Rust, C and C++. | done |
| 12 | [Java bytecode mutation](../java.md#mutating-the-compiled-classes) | Mutants in compiled classes, for generated code and for Kotlin, Scala and Groovy. | done |
| 13 | [LLVM IR mutation](../llvm.md) | Mutants for clang and Rust builds, C++ templates and headers included. | done |
| 14 | [Machine code mutation](../native.md) | Mutants in native programs for x64 and Arm64. | done; Windows on x64 only, not tested on a Mac |
| 15 | [Faster .NET runs](../performance.md#what-mutato-shows) | Faster than Mutato on [five of six runs](../benchmarks.md#next-to-mutato), where preview 7 was on one. | done; Mutato still leads on fast unit tests and on mutate.net's own code |
| 16 | [The tests that matter first](../performance.md#the-tests-that-matter-first) | C# and F# runs start with the tests that are likely to kill a mutant. | done |
| 17 | [Sign-in to read the dashboard](../dashboard.md#ask-for-a-sign-in) | With a read key set, every page, the API and live runs need a key or a sign-in. | done |
| 18 | [Several projects and test projects in one run](../several-projects.md) | Also projects of different languages, in one report. | done |
| 19 | [Code coverage in the reports](../code-coverage.md) | Line, branch and method coverage next to the mutation score, in all languages. | done |
| 20 | Hand-edit tests for the new languages | Proof that a switched-on mutant behaves exactly like the same edit made by hand. | done |
| 21 | [How to kill `ConfigureAwait` mutants](../configure-await.md) | Tests that fail when the call is changed. The mutants stay in the score. | done |
| 22 | [Mutants of parallel tasks](../parallel-tasks.md) | `Task.WhenAll`, `Task.WhenAny`, `Parallel.ForEach` and `Parallel.ForEachAsync`, in C# and F#. | done |
| 23 | [`MutateNet.Testing`](../configure-await.md#countingcontext) | A small package for test projects, with the `CountingContext` those tests need. | done, on [NuGet](https://www.nuget.org/packages/MutateNet.Testing) |
| 24 | [Settings files](../configuration.md) | Settings for each language, in one file or several, in JSON or TOON. | done |
| 25 | [`.runsettings`](../runsettings.md) | C# and F# test projects that depend on the file run as they do in `dotnet test`. | done |
| 26 | A place for feedback | Issue forms, [GitHub Discussions](https://github.com/rafsanulhasan/mutate.net/discussions) and a [call for testers](../../README.md#help-test-it). | done |
| 27 | [Comparison with Mutato](../comparison.md#next-to-mutato-a-new-c-and-f-tool) | A benchmark against [Mutato](https://mutato.dev/), and its place in the comparison. | done |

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
