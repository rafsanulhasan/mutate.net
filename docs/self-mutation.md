# mutate.net tested by itself

The whole mutate.net solution, all 20 projects with code, was mutated with mutate.net and tested with its own xUnit v3 tests on
Microsoft.Testing.Platform. This page has the result of each project, how to repeat it, and the mutants that are left, each with
the reason. A mutant that is left is counted as survived, also when it is equivalent.

## Results

Mutants is killed + survived + not covered, and the score is killed ÷ mutants. Timeouts, hit limits, compile errors and runtime
errors are not mutants, so they have columns of their own ([how mutants are counted](benchmarks.md#how-mutants-are-counted)).

| Project | Mutants | Killed | Survived | No coverage | Score | Timeouts | Hit limits | Compile errors | Runtime errors | Ran on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| `Mutate.Core` | 6,336 | 6,324 | 12 | 0 | 99.81% | 10 | 105 | 34 | 0 | cloud |
| `Mutate.Mtp` | 3,617 | 3,558 | 50 | 9 | 98.37% | 144 | 27 | 22 | 3 | PC |
| `Mutate.CSharp` | 7,971 | 7,955 | 16 | 0 | 99.80% | 8 | 98 | 87 | 0 | cloud |
| `Mutate.FSharp` | 4,048 | 4,042 | 6 | 0 | 99.85% | 3 | 21 | 37 | 0 | PC |
| `Mutate.JavaScript` | 515 | 513 | 2 | 0 | 99.61% | 27 | 0 | 0 | 0 | cloud |
| `Mutate.Rust` | 637 | 637 | 0 | 0 | 100.00% | 4 | 1 | 6 | 0 | cloud |
| `Mutate.Go` | 480 | 480 | 0 | 0 | 100.00% | 8 | 1 | 7 | 0 | cloud |
| `Mutate.Python` | 744 | 744 | 0 | 0 | 100.00% | 19 | 1 | 4 | 0 | cloud |
| `Mutate.Java` | 994 | 980 | 7 | 7 | 98.59% | 7 | 10 | 6 | 0 | cloud |
| `Mutate.Compiled` | 317 | 312 | 5 | 0 | 98.42% | 40 | 3 | 0 | 0 | cloud |
| `Mutate.Cpp` | 950 | 947 | 3 | 0 | 99.68% | 4 | 2 | 7 | 0 | cloud |
| `Mutate.Php` | 426 | 426 | 0 | 0 | 100.00% | 14 | 0 | 1 | 0 | cloud |
| `Mutate.Assembly` | 2,202 | 2,201 | 1 | 0 | 99.95% | 0 | 37 | 9 | 0 | cloud |
| `Mutate.Tree` | 397 | 396 | 1 | 0 | 99.75% | 13 | 4 | 1 | 0 | cloud |
| `Mutate.Testing` | 10 | 9 | 1 | 0 | 90.00% | 5 | 0 | 0 | 6 | cloud |
| `Mutate.Cli` | 6,997 | 6,967 | 30 | 0 | 99.57% | 38 | 31 | 60 | 0 | PC |
| `Mutate.Tool` | 13 | 8 | 2 | 3 | 61.54% | 0 | 0 | 0 | 0 | PC |
| `Mutate.Dashboard` | 2,563 | 2,514 | 21 | 28 | 98.09% | 23 | 17 | 16 | 0 | PC |
| `Mutate.Dashboard.Client` | 1,018 | 1,014 | 1 | 3 | 99.61% | 15 | 8 | 6 | 0 | PC |
| `Mutate.Runtime` | 491 | 482 | 9 | 0 | 98.17% | 38 | 7 | 8 | 8 | PC |
| **All** | 40,726 | 40,509 | 167 | 50 | 99.47% | 420 | 373 | 311 | 17 |  |

- Measured on 2026-12-26 with the code of pull request 126 (commit `1dda211`), before preview8.
- Cloud: Linux with 4 processors, 4 mutants at once. PC: Windows 11, held to 8 of its 16 logical processors, 8 at once. The slowest projects ran on the PC.
- The run before it, on 2026-12-25 with the code before those tests, killed 33,393 of 40,373 (82.7%). Preview7 had 24,109 of
  24,279 (99.3%), with fewer languages, fewer mutators and an easier `ConfigureAwait(false)` mutant
  ([why it is harder now](configure-await.md#what-a-kill-tells-you)).
- Stryker.NET and Mutato were run on the same commit with the same tests: see
  [comparison.md](comparison.md#three-tools-on-mutatenets-own-code).
- `Mutate.App` has no code of its own: it is `Mutate.Tool`'s `Program.cs` in another package. `Mutate.Tool` is only that start
  code, and tests start it as a process of its own, where no mutant is switched on.
- Tests that take over 5 seconds were left out of the runs, because each starts whole builds and a run would take days. They pass in
  the normal test runs, and can only add kills. For `Mutate.Dashboard.Client` and `Mutate.Tool` they were in.
- The [architecture tests](architecture-tests.md#mutatenet-languages-that-do-not-know-each-other) of `Mutate.Architecture.Tests` came later, so no `arch.*`
  mutants are in the table.
- A run without a system's tools skips the tests that need them. The PC has no CMake, Clang, NASM, Java or PHP, so those projects
  ran in the cloud.

## The tests

| Test project | Tests |
| --- | ---: |
| `Mutate.Core.Tests` | 1,713 |
| `Mutate.Cli.Tests` | 1,523 |
| `Mutate.CSharp.Tests` | 1,182 |
| `Mutate.Mtp.Tests` | 789 |
| `Mutate.Dashboard.Tests` | 613 |
| `Mutate.FSharp.Tests` | 367 |
| `Mutate.Assembly.Tests` | 241 |
| `Mutate.Cpp.Tests` | 165 |
| `Mutate.JavaScript.Tests` | 164 |
| `Mutate.Python.Tests` | 142 |
| `Mutate.Rust.Tests` | 111 |
| `Mutate.Java.Tests` | 102 |
| `Mutate.Go.Tests` | 84 |
| `Mutate.Tree.Tests` | 68 |
| `Mutate.Compiled.Tests` | 68 |
| `Mutate.Php.Tests` | 54 |
| `Mutate.Architecture.Tests` | 14 |
| `Mutate.Testing.Tests` | 10 |
| **All** | **7,410** |

These are the tests of today, with a few that were added after the runs for mutants that were left. `Mutate.Dashboard.BrowserTests`
needs a browser and is not in the table.

- **Integration tests** start the real thing on the small projects in `tests/fixtures`: whole runs of the tool in several languages,
  MSBuild and fsc, a dashboard on a real port, and test applications on Microsoft.Testing.Platform and VSTest.
- **Property tests** use CsCheck for C# (round trips, independence of order, agreement with a simple model) and FsCheck for the F#
  mutators. They also turn on the `property.*` mutators for the projects they test, so those mutants are in the numbers above.
- `tests/FakeProgram` stands in for `go`, `cargo`, `python`, `node` and the engines, and `tests/FakeTestApp` for a test host, so that
  every answer they can give is tested without a toolchain.

### Which system the tests ran on

| System | What ran | Result |
| --- | --- | --- |
| Linux x64 (Ubuntu, .NET 11) | Every test project, and the mutation runs marked "cloud" | All pass, 3 skipped |
| Windows 11 x64 (.NET 11) | Every test project, and the mutation runs marked "PC" | All pass, 59 skipped for tools that are not there and for other systems |
| macOS | Nothing: there was no Mac to run them on | Not known |

The tests that were added after the runs ran on Linux only.

| Tests for one system | Ran on Linux | Ran on Windows |
| --- | --- | --- |
| How busy the machine is, read from the real system (`MachineLoadTests`, one test each for Linux, Windows and macOS) | the Linux one | the Windows one |
| A full disk, with `/dev/full` (`DiskSpaceTests`) | yes | skipped |
| Files without an execute bit (`ProcessTests`, 2 tests) | yes | skipped |
| What a process holds open, from `/proc` (`RuntimeSwitchTests`) | yes | skipped |
| The dashboard as a systemd service (`DashboardProgramTests`) | yes | skipped |
| The dashboard's program behind a symbolic link (`ServiceCommandTests`) | yes | skipped, the user had no right to make one |
| Ctrl+C stops a run (`ToolProcessTests`) | yes | skipped, it would reach the tests too |
| Folders the user may not open (`StrykerImportTests`) | yes, in a run of its own as an ordinary user; skipped for root | skipped |
| Hard links by the system's own call, file names with or without case, programs that end in `.exe`: one test for all, which expects what the system does | the Linux side | the Windows side |

What differs between systems is passed in through `src/Mutate.Core/Platform.cs` where possible, so both answers are tested on every
system. The tests that need the real system are skipped on the others.

## Code that no test reaches

The tests aim at every line, branch and method of `src`. What is left falls into these groups. "Reached" is about the container that
the figures come from: Linux, .NET 11, run as root.

| Code | Why no test reaches it |
| --- | --- |
| `Mutate.Dashboard.Client/Program.cs` | The start of the program in the browser. The browser tests run it, but there it is WebAssembly, and .NET's coverage tools do not count that. |
| `Mutate.Dashboard/Service/WindowsSignInManager.cs`: the registry and the running programs; `KeyFolder.cs`, `Program.cs` (event log): the Windows side | Runs on Windows only. What decides anything is outside these lines and tested with stand-ins. |
| `Mutate.Python/PythonTestRunner.cs`: a pipe that breaks with an `IOException`; every `OperatingSystem.IsWindows() ? … : …` | The other side of a choice between systems. |
| `Mutate.Core/NativeBinaries.cs` and the `UnauthorizedAccessException` side of other `catch … when` filters | Files the user may not open: root may open all. `StrykerImportTests` has such a test, which needs an ordinary user. |
| `Mutate.JavaScript/TestServerProcess.cs`: a server that ends between the check and the write | A race of microseconds. |
| The closing brace after an `await foreach` or `await using` that ends only by an exception (`LiveHub`, `ProjectWorker`, `ArchitectureTestRunner`) | The compiler puts a counter there, and the loop ends only when the program is stopped. |
| Branches without a decision in the source | The compiler makes them: the search tree of a `switch` over strings, the filter of a `catch … when` (one way for each kind of exception), `?.` on something that is never null, and the state machine of an `await`. |

## Repeat it

From the root of the repository, one project at a time (two runs at once slow each other down until mutants time out):

```bash
dotnet mutate run --project src/Mutate.Core/Mutate.Core.csproj --test-project tests/Mutate.Core.Tests/Mutate.Core.Tests.csproj \
  --property TargetFramework=net11.0 --output .mutate/Core --reporter json
```

Use a clone of its own, not the one you work in, and keep `--output` inside it: tests that look for `mutate.net.slnx` in the folders
above them fail otherwise. Leave out `--property` for a project with one framework. The tests of `Mutate.Runtime` are in
`Mutate.CSharp.Tests`, those of `Mutate.Tool` in `Mutate.Cli.Tests`, and those of `Mutate.Dashboard.Client` in
`Mutate.Dashboard.Tests`.

## The mutants that are left

Most change nothing that a caller could see, only the time something takes, or something on another system than the one the project
ran on. "Speed" means that the result is the same. The line numbers are those of commit `1dda211`.

### Mutate.Core

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| DiskSpace.cs:16, MachineLoad.cs:17 | property.algebra.swap-arguments (2) | `IsWindows()` and `IsMacOS()` swapped | Both are false on Linux, where this ran. Tests with given values check the code behind them. |
| FrameworkSelection.cs:27 | statement.remove-void-call | `ThrowIfNull(frameworks)` => nothing | The method it calls next checks the same argument. The line is gone since the run. |
| LlvmCoverage.cs:101 | property.stateful.other-end | `branches.Add(way)` => `Insert(0, way)` | The ways of a branch have no order in a report. |
| NativeBinaries.cs:25 | conditional.to-true | `!OperatingSystem.IsWindows()` => `true` | Linux. |
| PdfReport.cs:178 | rel.gt-to-ge | `x + width - 14 > Right` => `>=` | Differs only for an entry that ends exactly at the margin, which no sum of glyph widths gives. |
| RegexPatternMutations.cs:110 | conditional.to-true, rel.lt-to-le | `index < pattern.Length` | Past the end the pattern is not understood either way. The check is gone since the run. |
| ReportFormats.cs:161 | string.to-empty | `"–"` => `""` | A test looks for it since the run. |
| ResultCache.cs:54 | statement.remove-expression | `await OffContext.Leave()` => nothing | A small file is read before the first `await` has to wait. The test reads a large one since the run. |
| TargetFramework.cs:151 | math.max-to-min | `Math.Max(version.Build, 0)` => `Min` | A test compares two Windows builds since the run. |
| ToonDecoder.cs:34 | bool.false-to-true | `bool blank = false` => `true` | Only read after a first line, which sets it. |

### Mutate.Compiled, Assembly, Cpp, Tree and Testing

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Compiled: CompiledKind.cs:9 (2), Cpp: CppLanguageModule.cs:155 (2) | conditional.to-false | `IsWindows()`, `IsMacOS()` => `false` | Linux. |
| Compiled: CompiledTestRunner.cs:216 | bool.true-to-false | `CreateNoWindow = true` | Windows only: whether a console window opens. |
| Compiled: CompiledTestRunner.cs:277 | statement.remove-expression | `await _writing.WaitAsync(...)` => nothing | Two requests written at the same instant could mix. No test can arrange that. Not equivalent. |
| Compiled: CompiledTestRunner.cs:310, Tree: TestWorker.cs:95 | statement.remove-expression | `await` of the reader after the process was stopped => nothing | The reader ends by itself a moment later. |
| Assembly: AssemblySyntax.cs:206 | rel.lt-to-le | `i < text.Length` => `<=` | The loop has ended at the character before. |
| Cpp: CppTestRunner.cs:283 | rel.le-to-lt | `left <= TimeSpan.Zero` => `<` | Differs only when the time left is exactly zero. |
| Testing: CountingContext.cs:56 | bool.true-to-false | `return true` => `return false` | The value only fills a type parameter; nobody reads it. |

### Mutate.Java and Mutate.JavaScript

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Java: JavaEngine.cs:24 | string.isnullor-to-null-check | `IsNullOrEmpty(home)` => `home is null` | An empty JAVA_HOME then asks for `bin/java` in the current folder, which is not there. |
| Java: JavaLanguageModule.cs:49 (3), JavaProject.cs:310, 340 | null.coalesce-left, linq.\*, logic.and-to-or | which project file of a folder; a wrapper started with sh; the modules of a pom | Tests check each of them since the run. |
| Java: JavaProject.cs:294 (8) | several | `mvnw.cmd`, `gradlew.bat` | The names on Windows. |
| JavaScript: JavaScriptLanguageModule.cs:133 | string.to-empty | `"static"` => `""` | A test checks it since the run. |
| JavaScript: TestServerProcess.cs:111 | statement.remove-expression | `await WaitForExitAsync` => nothing | The output has ended, so the process is ending; the exit code is read a moment later. |

### Mutate.Mtp

These are from the run on Windows.

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Precompiler.cs:38, 163, 264, 369 (12) | several | the names of the compiler per system, and which system it is | Linux and macOS. The test that starts a compiler without an extension needs a symbolic link, which this Windows user may not make; it kills four of them on Linux. |
| QuickAck.cs:30, 33, 35 | several | a socket option of Linux | Linux only. |
| TestSandbox.cs:181 (2) | several | `LinkUnix(existing, link)` | Linux and macOS; killed on Linux. |
| RunSettings.cs:168, SolutionFile.cs:32, TestProjects.cs:184 | property.algebra.swap-arguments | `Replace('\\', DirectorySeparatorChar)` | On Windows both are the same character; killed on Linux. |
| CoverageInstrumenter.cs:73, 87, 436 | several | the order of a type's methods, the flag of a strong name, a source file by its full path | Tests check each of them since the run. |
| CoverageInstrumenter.cs:49, 306, 318 | several | a folder to look for references in; `All` => `Any`; `FirstOrDefault` => `LastOrDefault` | The first is only for assemblies of which the enum types must be known. For the second, overloads of one name of which only some are left out. At most one reference has the name. |
| ControlPage.cs:64 | statement.remove-void-call | `Interlocked.MemoryBarrier()` => nothing | Order between processes on x64, where the hardware keeps the order of writes. |
| MtpHost.cs:276 | statement.remove-expression | `TestNodesUpdated -= Collect` => nothing | The handler goes on filling a dictionary nobody reads: memory only. |
| MtpHost.cs:292, 315, 364 | statement.remove-void-call | `_quickAck.Arm()` => nothing | Speed, on Linux only. |
| MtpHost.cs:352, VsTestHost.cs:293 | async.configure-await-capture | `ConfigureAwait(false)` | The caller has left its context before. |
| MtpTestRunner.cs:404 | conditional.to-true | `i == 0` => `true` | The same counts are then kept with every test; only the first is read. |
| MtpTestRunner.cs:683, 753, Precompiler.cs:110, 152 | property.parallel.* | a lock, `TryAdd`, `GetOrAdd` | Two threads would have to be there at the same instant. The lock is right, so not equivalent; the others give the same value twice. |
| Precompiler.cs:125, 139, 161, 177, 338, 352 (2) | several | how many compilers at once, names of temporary files, cleaning up, waiting for the rest after a failure | Speed, and files in the temporary folder. |
| PropertyTestInputs.cs:213-215 (3) | bit.shr-to-ushr | `z >> n` => `z >>> n` | z is a ulong. |
| TestHost.cs:123 | statement.remove-expression | `await timer.CancelAsync()` => nothing | The delay's timer lives until the limit; the source is disposed right after. |
| TestProjects.cs:33 | statement.remove-void-call | `found.Sort(...)` => nothing | Windows lists the files of a folder in order. |
| TestSandbox.cs:128 | conditional.to-true | "is read-only" => `true` | Clearing the flag of a file that lacks it changes nothing. |
| VsTestHost.cs:154, 155 | property.algebra.swap-arguments | `WhenAny(accept, exited)` => swapped | Matters only when both end before the call. |
| VsTestHost.cs:163 (2) | statement.remove-expression, bool.true-to-false | `NoDelay = true` | Speed. |
| VsTestHost.cs:313 | property.parallel.interlocked-to-plain | disposing twice at the same instant | No test can arrange that. Not equivalent. |
| VsTestHost.cs:330 | statement.remove-expression | `await _reading` => nothing | The reader ends by itself once the socket is closed. |
| VsTestHost.cs:679 | pattern.gt-to-ge | `> MaxMessageBytes` => `>=` | Differs only for a message of exactly 1 GiB. |

### Mutate.Cli

From the run on Windows.

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| CliApp.cs:1396 | logic.remove-not | `!dotnet` => `dotnet` | Not equivalent: seen only where a language names the project file in another way than the command line and code coverage is measured. |
| CodeCoverageRun.cs:77 | statement.remove-expression | `await _measuring.WaitAsync(s_patience, ...)` => nothing | Then a measurement that is almost done is shown as a step. |
| ConfigFiles.cs:365 | bool.false-to-true | `encoderShouldEmitUTF8Identifier: false` | This encoding only reads. |
| FrameworkRun.cs:79 | conditional.to-true | `Any(IsProperty)` => `true` | Copies the properties without need; the copy has the same content. |
| StepReporter.cs:77 | statement.remove-expression | `await heartbeat` => nothing | It was just cancelled, so it ends at once. |
| StrykerConfig.cs:515 | property.algebra.swap-arguments | `Replace('\\', DirectorySeparatorChar)` | Same character on Windows; killed on Linux. |
| TestSuggestions.cs:325 | regex.quantifier-to-lazy | `\s+` => `\s+?` | A capital letter must follow, so both take all the white space. |

### Mutate.FSharp

From the run on Windows.

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| CompilerCommand.cs:133 | async.configure-await-capture | `ProcessRunner.RunAsync(...).ConfigureAwait(false)` | The caller has left its context before. |
| FSharpLanguageModule.cs:232 | bool.false-to-true | ParseFile(..., cache: false) => true | The compiler service's parse cache: it is keyed by the text, so the tree is the same. Memory only. |
| FSharpMutantFinder.Lazy.cs:189, 262, FSharpMutantFinder.Store.cs:249 | initializer.empty-collection-expression-to-default | `[]` => a list with one default item | The callers leave out what has no name. |
| FSharpMutantFinder.Lazy.cs:318 | conditional.to-false | `IsTuple(type)` => `false` | Speed: which properties of a tuple are read is then looked up in the cache for syntax nodes. |

### Mutate.Dashboard

From the run on Windows.

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| DashboardApp.cs:41 | string.to-empty | `"wwwroot"` => `""` | Not equivalent: a dashboard that is published finds no style sheet then. The tests run a build, where ASP.NET Core finds the files in the projects. |
| DashboardApp.cs:52 | statement.remove-expression | `AddSystemd()` => nothing | Linux; a test there starts the program as systemd does. |
| DashboardApp.cs:104, 134, 255 | statement.remove-* | `TryAddSingleton(TimeProvider.System)`, `UseAuthentication()`, `UseAntiforgery()` | ASP.NET Core adds the first by itself with authentication, and WebApplication adds the second. UseAntiforgery: the pages have no forms that are posted. |
| KeyFolder.cs:17, 23 (3), Service/ServiceCommand.cs:185, 187 (2), 299 (3) | several | rights of a folder and a file, a symbolic link | Linux and macOS; killed on Linux. |
| KeyFolder.cs:27 (2) | string.to-empty | `"N"`, `".tmp"` | Names of a file that is moved away in the next line. |
| Service/WindowsServiceManager.cs:110 (2) | conditional.to-true, rel.gt-to-ge | `id > 0` | A service that has stopped has process id 0. |
| Service/WindowsSignInManager.cs:91-149 (25) | several | the sign-in entry in the registry, and ending the running dashboards | They change the registry of the user who runs the tests and end that user's dashboards, so no test calls them. |

### Mutate.Dashboard.Client, Mutate.Tool and Mutate.Runtime

From the runs on Windows.

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Dashboard.Client: Program.cs:5, 6 (3) | several | the start of the program in the browser | The browser tests run it as WebAssembly, where no mutant is switched on. |
| Tool: Program.cs:4, 7, 9 (2), 10 | several | the console's encoding, Ctrl+C | Tests start the tool as a process of its own for them, where no mutant is switched on. |
| Runtime: MutantControl.cs:365 | bool.false-to-true | `leaveOpen: false` => `true` | The page stays open until the process ends. Only a page that is refused stays open longer. |
| Runtime: MutantControl.cs:372 | statement.remove-void-call | `view.Dispose()` => nothing | The same: a page that is refused. |
| Runtime: MutantControl.cs:487 | eq.eq-to-ne | `ConfigureAwait(context == null)` => `!=` | Killed as a hand edit by `ConfigureAwaitReleaseTests`. The run does not see it: that test compiles the source of the helper into a sample. |
| Runtime: MutantControl.cs:596, 607, 633, 644 | async.whenall-to-whenany, whenany-to-whenall | the case of fewer than two tasks | With one task, or none, both are the same. |
| Runtime: PropertyMutants.cs:51, 57 | statement.remove-expression, rel.lt-to-le | `Thread.Yield()`, `GetTimestamp() < end` => `<=` | How long threads are held up, by less than a microsecond. |

### Mutate.CSharp

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Loading/InputsCache.cs:232 | async.configure-await-capture | `GetSourceGeneratedDocumentsAsync(...).ConfigureAwait(false)` | The method left the caller's context before. |
| MutantGenerator.cs:104 | conditional.to-false | `candidate.Original == node` => `false` | Speed: the same is computed without the cached value. |
| MutantKeys.cs:23 | conditional.to-true | the `members` cache | Speed. |
| MutantKeys.cs:41 | arith.plus-to-minus | `same + 1` => `same - 1` | Counts down instead of up: the keys still differ from each other. |
| MutationEngine.cs:61 | initializer.empty-collection-expression-to-default | `EquivalentMutants = []` | The only place that creates a result sets it. |
| MutationEngine.cs:155 | statement.remove-expression | warm-up of the references | Moves the time to another phase of --timings. |
| MutationEngine.cs:687, Mutators/Blazor/ComponentMutator.cs:72, Mutators/Store/FluxorTypes.cs:53 | linq.first-to-firstordefault, firstordefault-to-first (3) | the function or member around a node | There always is one. |
| Mutators/Reactive/ReactiveUIMutator.cs:43 | string.to-empty | `StartsWith("Create")` => `""` | Speed: a filter by name before the types are asked. |
| Mutators/Reactive/RxMutator.cs:40 | logic.or-to-and | the filter by name | Speed, as above. |
| Mutators/Reactive/RxMutator.cs:82 | conditional.to-true | `name == "RefCount"` => `true` | A test has another operator after Publish() since the run. |
| Mutators/Reactive/RxMutator.cs:90 | conditional.to-true | `name == "SelectMany"` => `true` | The type check drops what is made of the other operators. |
| Razor/RazorDocument.Views.cs:449 | arith.minus-to-plus | `statements.Count - 1` => `+ 1` | A safety net: the generator always writes the statement that is looked for. |
| TestFingerprints.cs:35, 38 | property.parallel.check-then-act (2) | GetOrAdd of a cache => check, then add | Made twice, the value is the same (speed). |
