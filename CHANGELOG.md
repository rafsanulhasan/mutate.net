# Changelog

All notable changes to mutate.net (the `dotnet-mutate` package). The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions are as NuGet shows them. Each release also has
its own notes in [docs/release-notes](docs/release-notes).

## [Unreleased]

### Added

- `--audit <percent>` (`"audit"`) tests a share of the mutants again after the run, every one with all tests in a fresh process, and reports those that
  end differently. The sample has mutants of every outcome and verdicts from earlier runs. Verdicts, score and exit code stay as they are. See [docs/audit.md](docs/audit.md).
- C# and F#: guards for endless loops and endless recursion that no mutant is in. Such a mutant took its whole time limit or ended the test process; now it is a hit limit.
  `--no-guards` (`"guards": false`) turns them off. See [docs/loop-detection.md](docs/loop-detection.md#c-and-f).
- Rust verdicts are reused between runs too, like those of every other language.
- A run that is stopped keeps its verdicts, in every language: Ctrl+C, Ctrl+Break on Windows, SIGTERM and a closed terminal end it in order, with the reports, the saved verdicts and
  exit code 4. The next run tests only the rest. Verdicts are also saved every 10 seconds, for a run that is killed. See
  [docs/budgets.md](docs/budgets.md#a-run-that-is-stopped).
- C# and F# runs start only as many test hosts as memory allows, and move them to the test project that needs them. The Bank finishes with 1 GB; the system
  ended it without a word before. See [docs/performance.md](docs/performance.md#little-memory).
- PHP has every kind of mutant in Infection's default set: 45 new mutators, among them less visible methods, arms of a `match`, `catch` and `finally`, regular expressions, `&&` and
  `||`, `mb_` and `bc` functions and default values. See [docs/php.md](docs/php.md#mutators).

- **Leave mutants out in every language, and say why.** `mutate-disable-line`, `mutate-disable-next-line` and blocks from `#START MUTATE_DISABLE_LINES` to
  `#END MUTATE_DISABLE_LINES` work in the comments of all languages; C# has `#region MUTATE_DISABLE_LINES` too. `MUTATE_ENABLE_LINES` switches mutants on again inside. Each takes several
  names and a reason, and compiled code follows the comments of its source. See [docs/leaving-mutants-out.md](docs/leaving-mutants-out.md).
- C# and F#: `[ExcludeFromMutationCoverage]`, in the package MutateNet.Testing or declared by yourself, leaves out a class, a member, a namespace or the project, in place or from
  one file with `Scope` and `Target`.
- `.editorconfig` says how much a survivor weighs, by mutator, group and path: `mutate_mutator.arith.severity = error`, `warning`, `suggestion`, `silent` or `none`. A survivor
  that is an error ends the run with exit code 5.
- C# and F#: `--ignore-method` (`"ignoreMethods"`) leaves out the calls of methods such as `*Log*`, with their arguments, as `ignore-methods` does in Stryker.NET.
- `--mutate` takes lines: `Domain/Money.cs:40-52`.
- C#: the comments of Stryker.NET (`// Stryker disable once Equality : reason`) are read. `migrate` keeps `ignore-methods`, and turns `{10..20}` spans in `mutate` into lines.
- C#: mutants for the texts in patterns (`is "a" or "b"`), and the LINQ mutants for `ImmutableArray`.
- [docs/stability.md](docs/stability.md): the score, the command line, the settings, the report format and the names of the mutators are frozen, with a list of each that a test checks,
  and a support level for every language.
- C# and F#: when tests fail before any mutant is active, the run shows what the first three of them said, not only their names.

- C# and F#: a survivor in code with locks, atomic operations, shared collections or threads is tested once more at the end, with pauses at the mutant. Some changes only matter when two
  threads meet there, and a test found them in one run and not in the next (1 of YamlDotNet's 10,912 mutants). A kill counts only when a test fails twice, and the same tests pass three times with
  the same pauses and the original code. See [docs/racing-tests.md](docs/racing-tests.md).

### Changed

- Mutants that a comment leaves out are ignored in the reports with the comment's place and reason.
- A comment with a name that no mutator has stops the run with exit code 2, with the file, the line and the nearest name. It had no effect before.
- `--fail-on-survivors` does not count survivors that `.editorconfig` makes a suggestion or silent.
- **One score rule: a timeout or hit limit counts as killed once a second look confirms it.** Every mutant that a limit stopped is tested again with higher limits. Stopped
  again while its tests end without it, it counts as killed; when every test passes, it survived, such as a loop that is only longer than before; without a clear answer
  it is `Unconfirmed`, a new status outside the score. Up to preview8 timeouts and hit limits were left out of the score. **Scores and totals can change without a change to
  your code: look at `--break-at` again.** See [docs/loop-detection.md](docs/loop-detection.md#moving-from-preview8).
- In `--format json`, `mutate-report.json` and TOON, `timeout` and `hitLimit` moved to the counts, `unconfirmed` is new, and `scoringRule` (2) names the rule. The dashboard
  keeps the score of older reports. Update the dashboard before the tool.
- A `ConfigureAwait` mutant that only makes its tests wait forever counts as survived: no test checked where the code goes on.
- **A verdict is reused only while nothing it depends on has changed.** A change to a helper of the tests or the code, a shared file, a fixture, generated code, a
  package, the SDK or a build setting left old verdicts in place before. In C# and F# an edit tests again the mutants whose tests can reach it; in the other languages
  any edit in the project tests every mutant again. Where mutate.net cannot tell what a test depends on, it tests the mutant again. See
  [docs/incremental.md](docs/incremental.md#when-a-verdict-is-reused).
- The result cache and the incremental file have a new format (version 5) and are for one operating system. Files from earlier versions are ignored, so the first
  run tests every mutant.
- PHP with Xdebug measures code coverage five times faster or more: 0.7 s instead of 8.8 s on the Calculator, about 11 s instead of about 60 s on the Bank. See
  [docs/performance.md](docs/performance.md#the-coverage-fixes-of-preview-9).
- C# and F# runs on large projects take less time: the mutated assembly runs optimized although the project was built as Debug, NUnit looks only for the tests a mutant needs, up to
  5,000 tests have coverage of their own, and a mutant that hangs waits 10 s instead of 30 s where tests start threads. A mutant in code that fills a cache runs only the tests
  that can reach it, not every test. On the same machine and day MoreLINQ took 2 min 39 s instead of about 5 min,
  Polly 14 min instead of 22 to 26, YamlDotNet 23 instead of 37, Scriban 20 instead of 35 to 38 and Mapster 20 instead of 26 to 30. See [docs/performance.md](docs/performance.md#large-real-projects).
- PHP runs take less time, processor time and memory: one PHPUnit process that has loaded everything makes a copy of itself for each mutant, instead of several that each load
  everything. See [docs/php.md](docs/php.md#speed).
- PHP: a mutant that makes the tests take more than twice their usual memory, and more than 16 MB, is stopped and reported as a hit limit.
- PHP: a loop that a mutant makes endless without being part of it ends at a hit limit too, instead of after the time limit.
- PHP with PCOV: PCOV is switched off while the mutants are tested. It made loops about five times slower.
- `--since` compares with the commit where the branch left the ref, not with the ref's tip. What others added to `main` since no longer counts as changed.
- `--mutate` patterns that match no file stop the run with exit code 2; it was a success before, also with `--break-at`. When only some match nothing,
  the run warns.
- An unknown name in `--exclude-mutator`, `--include-mutator`, `--disable-equivalent-filter` or their settings stops the run with exit code 2 and the
  nearest name. It was ignored before.

- **Vitest runs are faster than StrykerJS now, with a quarter of the memory of preview8:** 45 s instead of 57 s and 1.4 GB instead of 5.3 GB on the TypeScript Calculator
  (StrykerJS: 48 s, 1.9 GB), 154 s instead of 209 s on the Bank's React module (StrykerJS: 177 s). A mutant's test files run in mutate.net's order and
  stop at the first failure. Node.js keeps its compiled code in `.mutate/node-compile-cache`. See [docs/performance.md](docs/performance.md#speed-and-memory-in-preview-9).
- Large C# projects load faster: `Mutate.Cli` in 41 s instead of 6 min 48 s. Mutants that do not compile are found by halving.
- C# and F# test hosts use less memory: the Bank with all tests peaks at 3.7 GB instead of 5.4 GB. A `DOTNET_GCgen0size` of your own still counts.
- JavaScript and TypeScript: an endless loop that does not hold the active mutant ends as a hit limit after a moment, not at the time limit, with Vitest, Jest, Mocha, Jasmine and Cucumber.

### Fixed

- C# and F#: one test that takes longer than two minutes no longer ends the run with an unhandled error before the first mutant. A test has 10 minutes when it runs for the first time,
  and slow tests get more time whenever they run again. A test that never ends is named, and the run stops with exit code 1.
- JavaScript, Rust, Go, Python, Java, C, C++ and PHP: when a tool such as `go` could not be started, mutate.net went on while it was still reading the project's files. On Windows
  these could not be deleted or moved at that moment.
- C#: mutating an ASP.NET Core app whose Razor Pages, views or controllers are in another project no longer fails before the first mutant. The mutated app answered 404 for those
  pages, because a build names their projects in a file that MSBuild leaves out when only the compiler's inputs are asked for.
- C# and F#: the mutants `property.parallel.check-then-act` and `property.parallel.interlocked-to-plain` could survive in one run and be killed in the next, because a thread that updated
  something else ended their wait for a second thread (1 of Polly's 2,006 mutants). Only a thread that updates the same thing ends it now.
- C# and F#: one test that failed once without a mutant made mutate.net believe that the tests depend on their order, and hundreds of mutants then ran again in new processes with every
  test. Now a test has to fail twice in the same order.
- C#, `--il generated`: the same mutants and the same verdicts in every run. The files from source generators came in another order each time. So the static constructor of a class
  from several files was mutated for only one of them, and verdicts were not reused. A mutant that turns the check of a filled cache around (`_customer ??= ...`) survived when an earlier
  test had filled it; now it runs in a fresh process.
- C# and F#: a mutant with a test process of its own could be killed by a test that fails there without the mutant too, because the tests run in another order there and one of them
  changed static settings that another expects (206 of Mapster's 4,689 verdicts differed between two runs). Such a kill now counts only when the test passes without the mutant after
  the same tests; otherwise the mutant is tested in an order in which all tests pass. In such a project, a mutant that survives in a warm test process also runs once more in a
  fresh one, since an earlier test can have filled the settings that it changes. A kill by some of the tests has to hold in the project's own order too. The same goes for a
  kill that is judged again because its test process ended early. See [docs/static-mutants.md](docs/static-mutants.md#how-they-are-tested).
- C# and F#: with some mutants one test ends the test process and another one fails. The verdict was a runtime error or a kill, depending on which came first (Polly). Now, after a
  crash, the tests run one at a time until one fails, and the mutant is killed.
- C# and F#: a mutant counted as killed because an earlier test had left a mapping behind that made the test fail without the mutant too, and a later test removed it before mutate.net
  checked (1 of Mapster's 4,689 verdicts in one of three runs). In projects whose code keeps such state every kill is now checked at once.
- C# and F#: after a mutant that filled the memory, the run went on with one or two test hosts until its end, and one that did so again and again ended the run. Now the number of hosts
  recovers (Scriban).
- C# and F#: a mutant that fills the memory is stopped and reported as a hit limit when its test process takes more than four times what the tests need without a mutant, and more
  than 2 GB. Before, the system ended test processes, those of other mutants too, or a Windows machine was full: up to 50 GB with Scriban.
- C# and F#: a mutant that ends its test process with a full stack is a hit limit, like endless recursion that mutate.net stops itself. It was a runtime error, or a kill when
  another test came first and failed (Scriban, Mapster).
- C# and F# on Windows: test processes that crash end at once. Windows Error Reporting kept them for 2 to 4 seconds, so endless recursion without a guard was a timeout there instead of a
  hit limit. Only the processes that mutate.net starts are affected; Windows' settings stay as they are.
- JavaScript with a test command on Windows: when a limit stops a mutant, the processes of the command end too. They went on, for ever if the mutant made them endless, and the next test
  process could not start while one of them held its folder.
- C# and F#: a mutant counted as killed when an earlier mutant had left a dirty object in a pool and the next test met it (about 10 of YamlDotNet's 10,912 mutants). In a project that
  keeps such state, a kill in a warm process now counts only when the same test fails again. See [docs/static-mutants.md](docs/static-mutants.md#how-they-are-tested).
- C# and F# on Windows and macOS: tests that nest deeply could fail before the first mutant, because mutated methods need more stack (Scriban). Test processes now get 8 MB for each
  thread, as on Linux. Set `DOTNET_Thread_DefaultStackSize` yourself, and yours counts.
- C# and F#: a mutant whose test process fails without a result gets one more process before it counts as a runtime error. About one in 10,000 failed for no reason of the
  mutant's (YamlDotNet, Scriban).
- C# and F#: when a warm test process crashed, the mutant in it was a runtime error even if a thread of an earlier mutant was the reason (about 5 to 10 of YamlDotNet's 10,912 mutants
  per run, other ones each time). Such a mutant now gets a test process of its own first.
- C#: a mutant in the condition of a `Debug.Assert` or `Trace.Assert` could survive wrongly once a test had cleared `Trace.Listeners`, since no assertion fails after that in the
  same process. It now runs its tests in a fresh process. See [docs/static-mutants.md](docs/static-mutants.md).
- C# and F#: tests that read files by a path from their output folder, such as `../../../TestFiles`, failed without any mutant. The copy of the test output that a run uses now
  lies beside the original, equally deep (`bin/mutate-<id>/net10.0`), and is deleted after the run.
- C#: signed projects whose version is set while building, for example by MinVer, could not be tested ("The test host stopped responding"), because the mutated assembly had
  another version. It has the versions of the built assembly now.
- JavaScript, with Mocha, Jasmine, Cucumber or Karma: a mutant that ended the test process while something the tests had started was still running, such as a server, held
  the run until its time limit. It is killed at once now.
- C# and F#: the second look at mutants that time out waited a minute for each of them in projects whose tests use threads of their own, such as Polly's. It waits a third
  of that now, and the console shows how far the second look is.
- C# and F#: test processes that were killed at a time limit went on being counted as running. After many of them a run believed that memory was short, and tested one mutant at a
  time.
- mutate.net started by `dotnet test`, an MSBuild target or another `dotnet` command failed to build projects whose `global.json` names another SDK.
- The console repeated "100%" for every mutant whose verdict was checked again.
- Windows: with several test projects the coverage pass of the second waited for the first, because each new test process had the memory of all the others looked up the slow way.
- `--confirm-kills`: when a mutant was tested again without a flaky test, the test that then killed it was not checked itself. Now it is.
- Razor Pages: a `razorpages.remove-tag-helper-attribute` mutant that takes the only `asp-route-*` attribute from a form left the form its `action`, so it could survive tests that
  fail with the attribute removed by hand.
- C#: a mutant in the code of an attribute, such as the `@rendermode` of a Blazor component, survived when a library had read the attribute before in the same process. It runs in a
  fresh one now.
- Blazor: the reports say what a `blazor.remove-attribute` mutant of `@bind` does. It stops showing the value; what is typed is still written back.
- JavaScript: a `--mutate` pattern that matches a folder, such as `src/**`, stopped the run with "Is a directory".
- The Bank sample's month-end test depended on a random order, so a few of its mutants were killed in one run and survived the next. So did the mutants
  of its contract references, about one in 40 runs each: their tests used an id without letters, so a missing upper case only showed with random ones.
- Code coverage hid two kinds of gaps, so figures can be lower than in preview8 for the same tests. See
  [docs/code-coverage.md](docs/code-coverage.md#two-gaps-that-other-tools-hide).
  - A lambda or closure that never ran counted as covered when the line around it ran. It is now a method that is not covered, on a partly covered line, in C#,
    F#, JavaScript, TypeScript, Python, Go, Rust, Java, C++ and PHP (with Xdebug).
  - An `if` without `else` whose condition was only ever true counted as fully covered, in C#, F# and PHP. The other languages had it right.
- Python functions written on one line were never shown as covered.
- PHP: a test that PHPUnit runs in a process of its own (`#[RunInSeparateProcess]`) failed, since that process did not load the project's classes.
- PHP with Xdebug: the branches of methods from traits were missing.
- C# and F#: when memory was short, the last mutants of a run could wait forever for a free test process.
- Two runs in one output folder crashed or mixed their results. The second one now stops with a message.
- SIGTERM left the work folder and test processes behind.
- `--no-test` on a solution or a project with references failed when they were never built. It builds them first.
- Rust: a `match` whose `_` arm is behind `#[cfg]` no longer keeps the mutated crate from compiling.
- After `kill -9`, a test that a mutant made loop kept a core busy for ever. On Linux it now ends by itself.

## [1.0.0-preview8] - 2026-12-27

### Added

- **Line, branch and method coverage** next to the mutation score, in every language whose tools can tell it: in the console summary, the HTML report (per file, with the
  lines no test runs marked in the source), JSON, Markdown, PDF, TOON, `--format json` and the dashboard. The figures are counted as the language's usual tool does:
  Coverlet for C# and F#, Istanbul for JavaScript and TypeScript, coverage.py for Python (3.12 or later), JaCoCo for Java, gcov or llvm-cov for C and C++,
  PHPUnit for PHP (with Xdebug or PCOV). Go and Rust have lines and methods, and no branches. The report says why when a figure is missing. The tests run
  once more over the original code, next to the rest of the run. `--no-code-coverage` (`"codeCoverage": false`) turns it off. See [docs/code-coverage.md](docs/code-coverage.md).
- Several projects and test projects in one run, with one report and one score: `--project` and `--test-project` can be repeated and take globs,
  and `"projects"` in `mutate.json` is a list. One test project can test several assemblies, several test projects can test one,
  and the projects can be of different languages. A test project given as the project stands for all the projects it references (it stopped
  with an error when there were several). A language's own settings can have a list too, and a run mutates the projects of every language the
  settings name. See [docs/several-projects.md](docs/several-projects.md).
- `--solution` mutates F# projects too. Together with `--project`, it mutates only those projects of the solution; `--project` had no effect there before.
- **Java, C, C++ and PHP**, all experimental: point `--project` at a `pom.xml`, `build.gradle`, `CMakeLists.txt` or `composer.json`. Java runs on
  Maven or Gradle with JUnit 4, 5, 6 or TestNG; C and C++ on CMake with CTest and GoogleTest; PHP on PHPUnit 9 or later. 57, 51 and 65 mutators (Java and PHP have 42 and 36 more for streams, see below),
  per-test coverage, the hit limit, the result cache and all reports work as in the other languages. See [docs/java.md](docs/java.md),
  [docs/c-and-cpp.md](docs/c-and-cpp.md) and [docs/php.md](docs/php.md). The standalone installers have them as the parts `java`, `cpp` and `php`.
- `--test-filter` works for Java, C, C++ and PHP too. JUnit tags, CTest labels and PHPUnit groups are the `Category`.
- `--property Name=Value` sets a CMake variable for C and C++ projects.
- **Assembly** (experimental): hand-written `.s`, `.S` and `.asm` files in CMake projects are mutated along with the C and C++: GNU assembler on
  x64 and Arm64, NASM on x64. 26 `asm.*` mutators, with coverage, the hit limit and all reports. `list-mutators --language assembly` lists
  them; the standalone installers have it in the part `cpp`. Tried on Linux only. See [docs/assembly.md](docs/assembly.md).
- Samples: the Bank and the Calculator in Java, C, C++ and PHP, and part of both in assembly (`-DASSEMBLY=ON` in the C versions).
- The dashboard shows projects you add by a folder or by a git address (GitHub, GitLab, Bitbucket or your own server): it finds their
  reports and keeps up with them. It can also run their mutation tests, which is off until `Runs:Enabled` is set, because a
  run executes the project's code. See [docs/dashboard.md](docs/dashboard.md#add-projects).
- `--dashboard-live` (`"dashboard": { "live": true }`, or `MUTATE_DASHBOARD_LIVE=1`) shows a run on the dashboard while it goes on, over
  WebSocket or plain HTTP (`--dashboard-live-transport`). See [docs/dashboard.md](docs/dashboard.md#watch-a-run-live).
- The dashboard can ask for a sign-in before it shows anything, live runs and the API included: set `Dashboard:ReadKeys`. Without a read key,
  reading stays open as before, and the log says so. `Dashboard:PublicBadges` keeps badges in READMEs working. See
  [docs/dashboard.md](docs/dashboard.md#ask-for-a-sign-in).
- Documentation: benchmarks of Java, C, C++ and PHP next to PIT, Mull and Infection. mutate.net is about twice as fast as PIT and Infection on both
  samples. Mull is faster on the small C and C++ sample and slower on the large one. See [benchmarks.md](docs/benchmarks.md#the-two-samples-in-every-language).
- Documentation: [a page for Python](docs/python.md), and examples from the Bank and Calculator samples and mutate.net itself on every page. All languages were
  timed again with preview8 on one machine. Gremlins finishes the Bank sample when it gets a memory limit; mutate.net is 4.6 times as fast there. See
  [benchmarks.md](docs/benchmarks.md#the-two-samples-in-every-language).
- Documentation: a benchmark and comparison with [Mutato](https://mutato.dev/) 0.9.10, a new C# and F# tool. It finished first on five of six
  runs against preview7 and finishes first on one of six now, with 35 to 41% fewer mutants. See [benchmarks.md](docs/benchmarks.md#next-to-mutato).
- Playwright for .NET: 15 `playwright.*` C# mutators. Nine turn on by themselves for projects with Playwright tests and change what
  only a browser or an HTTP client notices (hidden elements, disabled controls, lost roles, labels, links, failed answers, hidden
  errors, redirects, authorization); six change page objects and other code that uses Playwright. See
  [docs/playwright.md](docs/playwright.md).
- **Razor Pages and MVC views**: `.cshtml` files are mutated, their C# and their markup, and reported at their place in the file. 14
  `razorpages.*` mutators (11 by default) for output, partial views, sections, attributes, tag helpers and what a page handler answers. See
  [docs/razor-pages.md](docs/razor-pages.md). `init` writes `**/*.cshtml` for a project with such files.
- **Stores**: `store.*` mutators for Fluxor (C#, F#), Elmish (F#), Redux, Redux Toolkit, Reselect, `useReducer`, NgRx, redux-observable and redux-saga
  (JavaScript and TypeScript), Yew and Yewdux (Rust) and Bubble Tea (Go): ignored actions, members that keep their old value, a state that is
  changed instead of copied, missing cases and slices, skipped effects, middleware, and selectors without memoization. They turn on by themselves. The Calculator
  sample has such a store in each of the five languages. See [docs/stores.md](docs/stores.md).
- **Reactive libraries**: `rx.*` mutators for Rx.NET and R3 (C#), System.Reactive and FSharp.Control.Reactive (F#), RxJS (JavaScript and
  TypeScript), RxPY (Python), RxJava and Reactor (Java), RxPHP (PHP), RxGo and samber/ro (Go), rxrust and futures (Rust): operators that
  combine, select, share or time values differently, operators left out, and errors and subscriptions nobody looks after. Seven
  `reactiveui.*` mutators for ReactiveUI view models and bindings in C#. They turn on by themselves. See
  [docs/reactive.md](docs/reactive.md).
- `--playwright-timeout-ms` (`"playwrightTimeoutMs"`, default 5000): how long Playwright waits by default in the sandbox, instead of
  its own 30 s, and at least 45 s for each mutant with such tests. Mutants that took a button away ended as timeouts before.
- `--wasm <file>` (`"wasm"`) mutates compiled WebAssembly modules from Rust, C and C++ instead of their sources, and runs the tests in
  them in a built-in runtime. The mutants (26 `wasm.*` mutators) are shown at their place in the source. The standalone installers have it
  as the part `wasm`. Experimental. See [docs/wasm.md](docs/wasm.md).
- `--native <file>` (`"native"`) mutates compiled test programs in machine code, on Linux and macOS (x64, Arm64; not tested on a Mac) and Windows (x64): Rust, Go, C++ with GoogleTest, or any
  program that exits with 0 when it passes. The instructions change in memory (on macOS in a copy), so nothing is compiled (26 `native.*` mutators). In
  the standalone installers it is the part `native`. Experimental. See [docs/native.md](docs/native.md).
- `--llvm "<build command>"` (`"llvm"`) runs a C, C++ or Rust project's own build once and mutates the LLVM IR that clang or rustc makes, so
  it reaches C++ templates and headers as the program uses them (26 `llvm.*` mutators). `--llvm-program <glob>` (`"llvmProgram"`) names the programs with the
  tests. Linux and macOS. In the standalone installers it is the part `llvm`. Experimental. See [docs/llvm.md](docs/llvm.md).
- `--bytecode off|generated|all` (`"bytecodeMutation"`) for Java projects: `generated` also mutates, in the compiled classes, what the source mutants
  do not reach: the code of Lombok, MapStruct and other annotation processors, and Kotlin, Scala and Groovy. `all` mutates every class there instead of in
  source. 28 `bytecode.*` mutators, off by default. Experimental. See [docs/java.md](docs/java.md#mutating-the-compiled-classes).
- **MAUI, browser WebAssembly and projects with several target frameworks** (C# and F#). mutate.net finds out which target framework the tests load
  and mutates that one. A MAUI app can be mutated on Windows and Linux through tests for `net11.0`, and on Windows its Windows code too. Tests that need an
  Android, iOS or Mac Catalyst device do not run. See [docs/platforms.md](docs/platforms.md).
- `--framework <name>` (`"targetFrameworks"`), repeatable, or `all`: the target frameworks to run the tests on, in one report.
- Test projects for `net11.0-browser` (MSTest) run inside WebAssembly under Node.js.
- Settings for each language: under `"languages"` in `mutate.json`, or in a file of their own such as `mutate.csharp.json`. The language's file wins
  over its part of `mutate.json`, and that over the top level. Existing `mutate.json` files work as before. Each file has a JSON schema, and
  `init --language <name>` writes one. See [docs/configuration.md](docs/configuration.md).
- The same settings files in TOON, for AI agents: `mutate.toon` and `mutate.csharp.toon`. `init --config mutate.toon` writes one.
- **`.runsettings` files** for C# and F# tests, on VSTest and on Microsoft.Testing.Platform: the one that a test project names with `RunSettingsFilePath`
  is used, or the one of `--runsettings <file>` (`"runSettings"`). `none` uses none. Environment variables, `TestCaseFilter`, `TestRunParameters`, adapter folders and
  the MSTest, NUnit and xUnit v2 sections apply; loggers and data collectors do not run. See [docs/runsettings.md](docs/runsettings.md).
- `--language <name>` keeps a run to one language when the settings or the folder have projects in several.
- A run notes settings that do not exist or are not for the language, and so have no effect. They were ignored silently.
- Documentation: [how to kill `ConfigureAwait` mutants](docs/configure-await.md), with xUnit tests that fail when the call is changed by hand
  too. The Bank sample has such a test.
- `MutateNet.Testing`, a package for test projects with `CountingContext`: a `SynchronizationContext` that shows whether an await goes back to its
  caller. No dependencies, for any test framework.
- C# and F#: five mutators for parallel tasks. `Task.WhenAll` ↔ `Task.WhenAny`, and for `Parallel.ForEach` and `Parallel.ForEachAsync`: only the first
  item, one item at a time (strong profile), and for `ForEachAsync` its exceptions lost. See [docs/parallel-tasks.md](docs/parallel-tasks.md).
- Samples: architecture tests for the Calculator in C#.
- Samples: `Calculator.Web`, `Calculator.PlaywrightTests` and `Bank.PlaywrightTests`; `Bank.BackOffice`, the Bank's back office with Razor Pages.

### Changed

- C# and F# runs put the tests that are likely to kill a mutant first, so projects with slow tests finish sooner. Static mutants run in stages
  inside their fresh process, starting with the tests that reach the rest of their file. Tests that killed other mutants of the file go
  first, and a verdict that is checked again starts with the test that killed before. See
  [docs/performance.md](docs/performance.md#the-tests-that-matter-first).
- When the coverage pass keeps at least 60% of the cores busy, xUnit v3 test processes run fewer tests side by side while mutants are tested. A
  `maxParallelThreads` of your own (`xunit.runner.json` or `CollectionBehavior`) is kept.
- C# and F# runs are faster ([what changed](docs/performance.md#what-mutato-shows)): test requests no longer lose 38 ms on Linux, xUnit v3 hosts look only at the
  classes they need, and mutants in static fields run only the tests that read the field.
- C# and F# tests are compiled to machine code ahead of time, in the sandbox only. The first run fetches the compiler from NuGet (26 MB) and keeps up to 512 MB of
  compiled assemblies in the user's local data folder. `--no-precompile` (`"precompile": false`) turns it off.
- C# and F# runs add test processes while cores are idle, up to three per core (at most 24) instead of two. They use more memory: 5 GB on the Bank sample. An explicit
  `--concurrency` is kept.
- C# and F#: endless loops that a mutant outside the loop causes, and endless recursion, end as hit limits instead of timeouts or a lost test process. See
  [docs/loop-detection.md](docs/loop-detection.md#c-and-f).
- `async.configure-await-capture` (C# and F#) is stricter: only a test that checks the caller's context kills it. Before, the await failed, so
  any test that awaited the call killed it. Scores go down where no test checks this (`Bank.Application` from 86.4% to 80.8%), and verdicts
  stored for this mutator are not reused. See [docs/configure-await.md](docs/configure-await.md#what-a-kill-tells-you).
- The dashboard's pages are Blazor components in the auto render mode, with a dark theme, and update by themselves. The addresses are the same;
  the HTML report on its own is now at `/report-html/...`. The container image has `git`.

### Fixed

- C# projects with interceptors from a source generator, such as ReactiveUI 28, no longer fail to build when mutated (CS9234).
- The JavaScript engine says that it needs Node.js 22.12 or later. It said 20 before, but it uses functions that Node.js 20 does not have.
- Go modules with `replace example.com/m => ../m`, and Rust crates with a `path` dependency outside their workspace, did not build in a run,
  because the copy of the project could not find the folder next to it.
- C# projects with several target frameworks: the first in the list was mutated, whatever the tests used, so a new MAUI app did not
  compile and other runs failed before the first mutant. Verdicts are stored for each framework.
- `init --project` given several times names them all.
- Blazor projects whose `.razor` files all lie in folders (as in the .NET templates) lost their components in every run after the first, so
  tests failed without a mutant.
- `init` and `migrate` leave empty lists out of the files they write.
- C# and F#: a mutant that keeps a static field or module value from being filled when it is first needed (`s_table ??= Load();` or
  `if isNull table then table <- load ()` removed) could survive or be killed depending on what ran before it in the same test process. It now
  gets a new process.
- C# and F#: the same for a static cache that is filled entry by entry (`TryGetValue` and then `cache[key] = value`, `GetOrAdd`, a `HashSet` of
  what was seen). Code that only runs when the entry is already there no longer counts as "no coverage" depending on `--concurrency`.
- FsCheck and CsCheck tests are found when `-t` names the folder of a test project instead of its project file. The search looked
  in the parent folder.

## [1.0.0-preview7] - 2026-12-24

### Added

- A JSON schema for `mutate.json` ([schema/mutate.schema.json](schema/mutate.schema.json)), so editors complete and check the file that
  `init` and `migrate` write. They named its address before, but the file did not exist.
- `--loop-detection both|hit-limit|timeout` (`"loopDetection"`) picks what stops a mutant that never ends, in every language.
  `both` is the default. `hit-limit` raises the timeout to 2 minutes, so that a deadlock still cannot hang the run. See
  [loop-detection.md](docs/loop-detection.md).
- Standalone packages that need no .NET, built by `build/installers/build.sh` and not in the package managers yet: a per-user Windows installer
  with winget manifests, `.deb` packages with an apt repository, Homebrew formulas, npm packages (`mutate-net`, for
  JavaScript/TypeScript) and archives. The Windows installer, apt and Homebrew let you choose the parts, grouped by
  language (each with its test runners and test frameworks), reporters and other tools; a run that needs a part that was
  left out stops with a message that says how to add it. The dashboard is a package of its own,
  `mutate-dashboard`. See [docs/installation.md](docs/installation.md).
- Installs without an administrator on every system. `install.sh` installs on Linux and macOS in the home folder, with the
  same choice of parts as the Windows installer. The Windows installer of the dashboard installs for the current user unless
  you choose the Windows service for everyone.
- Installers to download from the GitHub release: next to the Windows `.exe`, an `.msi` with the same choice of parts, one `.deb` with
  everything (`mutate-net-standalone`), a macOS `.pkg`, and `install.ps1` for PowerShell on every system. Each can install the dashboard too
  (off by default), and the dashboard has its own `.exe`, `.msi`, `.deb`, `.pkg` and `install-dashboard.ps1`. The `.pkg` files are not
  tested on a Mac and not signed. See the [installation guide](build/installers/installation_guide.md) and the
  [commands](build/installers/commands.md).
- `mutate-dashboard service install --key-file <file>` writes the first upload key to a file instead of the screen.
- F# mutators level with C#: 223 (30 before), every C# mutator whose syntax exists in F#, under the same ids but for
  numbers and list and array literals. New are
  statement and block removal, condition → `true`/`false`, the `List`/`Seq`/`Array`/`Set` functions and LINQ, string,
  math and regex mutators, options, patterns, `Checked`, `ConfigureAwait`, and the `strong` and `all` profiles.
  `--mutator-profile`, `--mutation-level` and `--include-mutator` now apply to F#.
- [docs/mutators.md](docs/mutators.md): every mutator by language, with the ones common to all languages.
- VSTest support: test projects without a Microsoft.Testing.Platform entry point (xUnit v2, NUnit, MSTest with
  Microsoft.NET.Test.Sdk 17+) run in VSTest's own `testhost`, kept warm between mutants. The platform is detected per
  test project. `.runsettings` files and data collectors are not used.
- Kill confirmation: `--confirm-kills` (`confirmKills`) runs each killing test again on the original code,
  `--confirm-runs` (`confirmRuns`, default 2) times; confirmed kills are `"killConfirmed": true`, flaky tests are
  listed under `flakyTests`, and mutants killed only by them are tested again without them. A kill whose test times out or
  crashes on the original code stands, but is not confirmed.
- Suggested tests for survivors: `report suggest-tests` asks Claude (default `claude-opus-5-6`, `--model`) for a test
  that kills each surviving or uncovered mutant of a report and writes them to `.mutate/suggested-tests.md`;
  `--mutant`, `--file`, `--max-suggestions` (default 10), `--output`, `--dry-run`, `--format json`. Opt-in: nothing
  is sent unless this command runs.
- JavaScript test runners: Mocha (8.2+), Jasmine (4+), Karma (also through Angular's `ng test`), Cucumber (9+), Tap
  (node-tap, `node:test`, tape) and any test command, next to Vitest and Jest: every runner StrykerJS supports.
  Detected from `package.json`; `--test-runner` (`testRunner`), `--test-runner-config` (`testRunnerConfig`),
  `--test-command` (`testCommand`), `--test-files` (`testFiles`) and `--test-node-args` (`testNodeArgs`) override it.
- Dashboard as a background service: `mutate-dashboard service install|uninstall|start|stop|status` registers a Windows
  service, a systemd unit or a launchd daemon with its own settings file and an upload key; `--settings <file>` reads
  settings from outside the program's folder. With `--user` it runs for your own account and needs no administrator: from
  the registry's `Run` key on Windows, a unit of your own systemd, or a launchd agent.
- `build/dashboard.sh` packs the dashboard as a self-contained program for Windows, Linux and macOS, and
  `.github/workflows/dashboard-image.yml` builds its image for linux/amd64 and linux/arm64 and can push it to Docker Hub.
- The dashboard's image is on Docker Hub: [`rafsanulhasan/mutate-dashboard`](https://hub.docker.com/r/rafsanulhasan/mutate-dashboard).
- `toon` reporter: `mutate-report.toon`, the score and every mutant in
  [TOON](https://github.com/toon-format/spec) (specification 4.4), a compact text form of JSON for language
  models: 73% fewer tokens than `mutate-report.json` on a report of 2,623 mutants.
- `pdf` reporter: `mutate-report.pdf`, an A4 report with the score against the thresholds, a table of files and every
  undetected mutant as a before and after. No new package: the writer is part of the tool.
- TUnit support, tested with TUnit 1.95: `[Explicit]` tests are left out as in a normal TUnit run (one of them used to
  stop the whole run as a failing test), `--test-filter` matches the class name without its constructor arguments,
  a mutant that fails only the test another one depends on (`[DependsOn]`) is killed, and TUnit's HTML, JSON, JUnit and
  GitHub reports are switched off in test hosts.
- FsCheck and CsCheck: their tests get the same generated inputs in every run (`--property-seed <n|random>`,
  `propertySeed`, default 0), and 17 `property.*` C# mutators turn on by themselves for the kinds of tests a project
  has: random, model-based, metamorphic, specification, parallel, equality, regression and performance.
  `--exclude-mutator property.*` turns them off. Test projects with parallel or performance tests get a mutant time
  limit of 30 s instead of 5 s unless `--timeout-ms` is set.
- Mutators for architecture tests (C#): 13 `arch.*` mutators (6 by default, 7 with `--mutator-profile strong`) break
  the design rules that NetArchTest and ArchUnitNET tests check: dependencies between layers, projects and packages,
  sealed, internal, names, namespaces, immutability, attributes. Each is a changed copy of the original assembly that
  only the architecture tests run against. `--architecture-tests` (`architectureTests`) names further such tests.
- Blazor: `.razor` files are mutated, `@code` and markup, with mutants reported at their place in the file; 17
  `blazor.*` mutators (event handlers, `@bind`, component parameters, child content, output, attributes,
  `EventCallback`, `StateHasChanged`, `ShouldRender`), 4 of them in the `strong` profile. Tested with bUnit. Before,
  `.razor` files got no mutants, so scores of Blazor projects will change. See [docs/blazor.md](docs/blazor.md).

### Changed

- Rust, Go, Python and JavaScript/TypeScript runs add test processes when cores sit idle, as C# and F# runs do: up to twice the
  cores (at most 24), or one per core for JavaScript/TypeScript. A project whose tests wait for a database or a network runs up to
  3.8 times as fast. An explicit `--concurrency` is kept as given.
- **Timeouts, hit limits and compile errors no longer count as mutants.** The total is killed + survived + not covered, the
  score is killed ÷ that total, and every reporter, the dashboard and `--format json` show the rest as counts of their own
  (`notCounted` in JSON and TOON). Scores differ from earlier versions, where a timeout counted as detected: check your
  `--break-at`.
- An endless loop stopped by the hit limit now has its own status, `HitLimit`, instead of `Timeout`. A `Timeout` is a test
  that ran past its time limit, such as a deadlock or an await that never completes. Saved verdicts and dashboard databases
  from earlier versions are read as before.
- The hit limit now works in the two places it was missing: the JavaScript command runner (Node.js 20.16, 22.3 or later) and
  Python code that runs on import.
- The README, the NuGet page and the installers describe mutate.net as "a fast, cross-platform, polyglot mutation testing
  tool for .NET, JavaScript/TypeScript, Python, Go and Rust".
- The samples are two applications now, a small Calculator and a large Bank, each in C#, F#, Rust, Go and Python, and in
  TypeScript: the Calculator on Vitest, the Bank's Angular and React modules next to its Blazor one. Each has unit and
  integration tests, F# has FsCheck tests too. See [samples/README.md](samples/README.md). The small projects that used to be
  in `samples/` moved to `tests/fixtures/`, where mutate.net's own tests use them.
- `bench/run_sample_benchmarks.py` measures both samples in every language, next to each language's own mutation tool.
- JavaScript/TypeScript: more test and config files are left out of mutation by default: `spec/`,
  `step_definitions/`, `features/support/`, `features/steps/`, `*Spec.*`, `*_test.*`, `*-spec.*`, `*.conf.*`,
  `.mocharc.*` and `cucumber.{js,mjs,cjs}`.
- The dashboard's container image is built on .NET's chiseled Ubuntu image: 133 MB instead of 313 MB, without a shell.
- Test hosts on Microsoft.Testing.Platform answer about 40 ms sooner per request on Linux, whatever the framework: on
  the Calculator sample (xUnit v3) a surviving mutant takes 7 ms instead of 42 ms. With a fixed `--concurrency 4`,
  mutate.net's core library takes 54.5 s instead of 71.9 s; with the automatic host count it takes as long as before, on fewer hosts
  and with less memory.
- Tests on Microsoft.Testing.Platform whose display name leaves out the class (TUnit, custom display names) are
  reported with it, and tests that still share a name are numbered (`Adds #2`), so the result cache can tell them
  apart. Cached verdicts that such tests cover run once more.
- F# projects are type-checked before they are mutated: changes that would not compile (`-` on strings) are no longer
  tried, which saves a second compile, and expressions over several lines and the holes of interpolated strings are
  mutated.

### Fixed

- Vitest projects with a browser-like environment (jsdom, happy-dom), such as React with Testing Library: the run stopped with
  "Cannot find module .../vitest-setup.mjs" when the tool is outside the project.
- A TypeScript class whose constructor calls `super()` and has parameter properties or field initializers no longer fails without
  any mutant active. As in StrykerJS, the body of such a constructor is not removed as a whole.
- Theory rows that share one test id on Microsoft.Testing.Platform (rows of class objects or F# unions, which xUnit v3 cannot
  tell apart): only the last row counted, so a mutant that an earlier row killed was reported as survived. One failing row
  now kills the mutant.
- Architecture tests run against the original assembly. A rule over every type of the assembly saw mutate.net's own
  types and stopped the run ("Tests fail without any mutant active").
- Without `--test-project`, a project that references the mutated one but holds no tests is no longer run as a test
  project, which ended the run with "did not start in server mode".
- `--solution` runs test the kills of a broken warm host again at the end, as project runs do.
- Found by [mutating the whole mutate.net solution with itself](docs/self-mutation.md) (24,109 of 24,279 mutants killed, 99.3%), each fixed
  with a test:
  - A C# project's embedded resources were missing from the mutated assembly.
  - C# mutants of `FormattableString` targets, of `new(a, b)` without a type, and of `default(T)` and `is not` in projects on
    older C# versions no longer fail to compile, and a `lock` whose body declares a local is mutated.
  - The opt-in culture and optional-argument mutators of C# now also take calls whose arguments hold a `?.`.
  - Places of some mutants in `.razor` files, and which generated C# files are left out.
  - F# projects could not be mutated when a path had a space, as with .NET in `C:\Program Files`, and on Windows a mutant that did not
    compile in a file of a subfolder ended the run.
  - A regex that ends in `[^` stopped the run while its mutants were made.
  - A mutant that waited for a JavaScript or .NET test process waited forever when the only one died.
  - A test application that broke off while it started on Microsoft.Testing.Platform was not tried on VSTest.
  - Python compile errors after an emoji were blamed on the wrong mutant.
  - `--since` misses no files whose names git writes in quotes.
  - `--mutation-level "Basic,Standard"` is refused instead of accepted by accident.
  - Names such as `CsCheck` in strings and comments of test files no longer turn on the `property.*` mutators.

## [1.0.0-preview6] - 2026-12-22

### Added

- F# support: `.fsproj` projects with F# or C# test projects on MTP, parsed with FSharp.Compiler.Service, compiled
  with the project's own fsc; 30 mutators (`list-mutators --language fsharp`).
- Output for agents and CI: `--format json` (`format`), the `github` reporter, `report survivors` and
  `report mutant <id>`, `--fail-on-survivors` (`failOnSurvivors`); exit codes 4 (incomplete) and 5 (survivors).
- Budgets: `--max-mutants` (`maxMutants`) and `--time-budget` (`timeBudget`); untested mutants are `Ignored` and the
  run is incomplete.
- Static mutants: marked `"static": true` and run in a fresh process; `--ignore-static` (`ignoreStatic`).
- Equivalent-mutant filters for C# (11, `equivalent.*`); `--keep-equivalent` (`keepEquivalent`) and
  `--disable-equivalent-filter` (`disableEquivalentFilters`).
- Mutator profiles for C#: `--mutator-profile default|strong|all` (`mutatorProfile`) with 41 opt-in mutators, and
  `--include-mutator` (`includeMutators`).
- Stryker.NET mutation levels: `--mutation-level Basic|Standard|Advanced|Complete` (`mutationLevel`); a Stryker
  config's `mutation-level` is carried over.
- TypeScript checker: `--ts-checker`, `--checker typescript|none` (`checker`).
- Test stages: `--test-stages` (`testStages`, default 3).
- Phase timings: `--timings` (`timings`).
- `bench/enterprise`: a generated banking-style solution for performance work.

### Changed

- C# and F# runs start one test host per logical core (at most 16; it was half the cores) and raise it up to twice
  the cores when the coverage pass finds idle cores. On a banking-style solution a run went from 606 s to 197 s.
- A mutant's covering tests run fastest first in stages; slower stages run only if nothing failed yet.
- The C# coverage pass runs each test twice, to find code that keeps state in the process; it can take up to twice
  as long.
- Verdicts saved by earlier versions (`mutate-cache.json`, `mutate-incremental.json`) are ignored once.
- F# test files are fingerprinted, so their verdicts are reused.

### Fixed

- C#: verdicts could differ between runs of the same code and tests, and some mutants were reported as killed
  although every test passed with them.
  - A run stopped at its first failure went on in the warm test host while the next mutant was tested. The host now
    ends a run before it takes the next; one that does not stop within 2 seconds is replaced.
  - Failures of a stopped run that were still being read could count against the next mutant. Each result now
    belongs to the run it came from.
  - Code that fills state the process keeps could be skipped or leave a mutated value behind. Its mutants now run in
    a fresh host.
  - A mutant could be reported as killed because an earlier mutant had broken the host. Killing tests now run again
    with no mutant active, 25 kills at a time, and a broken host's mutants are tested again.
  - A slow run is no longer a timeout while its tests keep finishing, up to three times the time limit.
  - The killing test in reports is the first failed one by name, not a random one.
- C#: a crash binding a lone `?.` call, `new T?()` mutants that did not compile, enum `== 0` constants.
- Rust: test ids could change between runs, because cargo lists test binaries in the order their builds finish.

## [1.0.0-preview5] - 2026-12-21

### Added

- Own dashboard: a self-hosted ASP.NET Core app (`src/Mutate.Dashboard`, SQLite, Docker image) that keeps every
  report per project and branch, charts the score over time and serves badges, and a `dashboard` reporter
  (`--dashboard-url`, `--dashboard-project`, `--dashboard-version`, `--dashboard-module`, `MUTATE_DASHBOARD_API_KEY`).
- IL mutation (`--il off|generated|all`, `ilMutation`): mutates source-generator output, or every method, in the
  compiled assembly with Mono.Cecil; 37 `il.*` mutators behind the same run-time switches as source mutants.
- Portable incremental file: `--incremental`, `--incremental-file`, `--no-incremental`, `--force`;
  `incremental`/`incrementalFile` in mutate.json. Stryker's `baseline` maps to it.
- Hit limit for endless loops in C#, JavaScript/TypeScript, Rust, Go and Python (`--hit-limit-factor`, `hitLimitFactor`).
- Score thresholds and exit code: `--threshold-high`, `--threshold-low`, `--break-at` (`-b`), `thresholds` in
  mutate.json; a score below the break threshold exits with code 3. Stryker's `thresholds` and `break-at` are read.
- Every report shows the thresholds, whether the score passed, and each outcome as a count and a percentage.
- `stryker` reporter: `mutation-report.json` in Stryker's mutation-testing-report-schema.
- Regex mutators for JavaScript/TypeScript (regex literals and `RegExp(...)` patterns), in both engines.
- Solution-wide runs: `--solution`, `--project-filter`, `solution`/`projectFilter` in mutate.json.
- Choosing tests: `--test-filter` (also `--test-case-filter`, `testFilter`), in `dotnet test --filter` syntax.
- `--base-path` for `migrate`.

### Changed

- Test sandboxes take almost no disk space: assemblies and native libraries are hard-linked, the sandbox is
  deleted after the run (`--keep-work` keeps it) and a full disk is reported in one line.
- Large test suites run their coverage pass in batches, with progress and the time left.
- Paths in a Stryker config are resolved from the folder the command runs in, as Stryker.NET does.

### Fixed

- A run against a suite of about 10,000 tests gave no result for over 25 minutes; its coverage pass now takes about
  a minute.
- A cancelled test run's results could be counted for the next mutant.

## [1.0.0-preview4] - 2026-12-21

### Added

- C# mutators that close the gaps with Stryker.NET: relational patterns, collection expressions, array
  initializers, string checks and methods, `yield`/`goto` removal, more operator swaps and the full math table.
- Regex pattern mutations (`regex.*`).
- Condition mutants on conditions that declare out variables.
- Stryker.NET migration guide in the NuGet readme and in `docs/migrating-from-stryker.md`.

### Fixed

- Mutants that break definite assignment together no longer drop every mutant of the method.

## [1.0.0-preview3] - 2026-12-21

### Added

- Reads Stryker.NET configs: `stryker-config.json` is used when there is no `mutate.json`, and `--config` / `-c`
  (also `-f` / `--config-file`) takes a Stryker config, converted in memory.
- `migrate` command with `--source` and `--target` to convert Stryker.NET configs, including focused ones, to
  mutate.json files.
- Run from a test project's folder, as with Stryker.NET: the referenced project is mutated.
- "still ..." progress lines and step durations for slow build, load and test steps.
- `--verbose` / `-v` with timestamps and per-step details.

## [1.0.0-preview2] - 2026-12-21

### Fixed

- C# test projects that were never built now build before the run.
- The Go engine works with Go 1.27 export data.
- The version is shown as NuGet shows it.

### Changed

- Python runs instrumented function copies only while one of their mutants is active (faster runs).

## [1.0.0-preview1] - 2026-12-21 (unlisted)

### Added

- First public preview: C#, JavaScript/TypeScript (Vitest, Jest), Rust, Go and Python; mutant schemata, per-test
  coverage, warm test hosts, incremental runs, JSON/HTML/Markdown reports.

[Unreleased]: https://github.com/rafsanulhasan/mutate.net/compare/v1.0.0-preview8...HEAD
[1.0.0-preview8]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview8
[1.0.0-preview7]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview7
[1.0.0-preview6]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview6
[1.0.0-preview5]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview5
[1.0.0-preview4]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview4
[1.0.0-preview3]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview3
[1.0.0-preview2]: https://github.com/rafsanulhasan/mutate.net/blob/main/docs/release-notes/1.0.0-preview2.md
[1.0.0-preview1]: https://github.com/rafsanulhasan/mutate.net/blob/main/docs/release-notes/1.0.0-preview1.md
