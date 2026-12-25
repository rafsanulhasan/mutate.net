# mutate.net tested by itself

The whole mutate.net solution, all 12 projects with code, was mutated with mutate.net, and its xUnit v3 tests on Microsoft.Testing.Platform were extended until
they killed every mutant that a test can kill. This page has the result of each project, how to repeat it, and the mutants that are
left, each with the reason. A mutant that is left is counted as survived, also when it is equivalent.

## Results

Mutants is killed + survived + not covered, and the score is killed ÷ mutants. Timeouts, hit limits, compile errors and runtime
errors are not mutants, so they have columns of their own ([how mutants are counted](benchmarks.md#how-mutants-are-counted)).

| Project | Mutants | Killed | Survived | No coverage | Score | Timeouts | Hit limits | Compile errors | Runtime errors |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Mutate.Core` | 4,589 | 4,575 | 14 | 0 | 99.69% | 12 | 77 | 17 | 7 |
| `Mutate.Mtp` | 2,151 | 2,114 | 37 | 0 | 98.28% | 118 | 21 | 13 | 0 |
| `Mutate.CSharp` | 5,731 | 5,651 | 80 | 0 | 98.60% | 2 | 36 | 59 | 0 |
| `Mutate.FSharp` | 3,033 | 3,030 | 3 | 0 | 99.90% | 4 | 16 | 26 | 2 |
| `Mutate.JavaScript` | 509 | 509 | 0 | 0 | 100.00% | 32 | 0 | 0 | 0 |
| `Mutate.Rust` | 539 | 539 | 0 | 0 | 100.00% | 4 | 1 | 5 | 0 |
| `Mutate.Go` | 454 | 454 | 0 | 0 | 100.00% | 8 | 1 | 7 | 0 |
| `Mutate.Python` | 725 | 725 | 0 | 0 | 100.00% | 16 | 1 | 4 | 0 |
| `Mutate.Cli` | 4,745 | 4,739 | 6 | 0 | 99.87% | 17 | 12 | 44 | 0 |
| `Mutate.Tool` | 12 | 12 | 0 | 0 | 100.00% | 1 | 0 | 0 | 0 |
| `Mutate.Dashboard` | 1,364 | 1,363 | 1 | 0 | 99.93% | 9 | 13 | 7 | 0 |
| `Mutate.Runtime` | 427 | 398 | 29 | 0 | 93.21% | 26 | 2 | 8 | 4 |
| **All** | **24,279** | **24,109** | **170** | **0** | **99.30%** | 249 | 180 | 190 | 13 |

- These runs were made with preview7. Since then, only a test that checks the caller's context kills a `ConfigureAwait(false)` mutant
  ([why](configure-await.md#what-a-kill-tells-you)), so most of those mutants, about 480 calls in `src`, would now survive. Not measured again yet.
- How long each project's run took is in [benchmarks.md](benchmarks.md#mutatenet-on-its-own-code).
- `Mutate.App` has no code of its own: it is `Mutate.Tool`'s `Program.cs` in another package.
- The slowest end-to-end tests were left out of the runs of `Mutate.Mtp`, `Mutate.Cli`, `Mutate.CSharp`, `Mutate.FSharp` and
  `Mutate.Runtime`, because each starts whole builds and a run would take hours to days. They pass in the normal test runs, and can
  only add kills.
- Measured on 2026-12-24 on Linux, with the code of pull request 75. Where a test was added or a source file changed after a
  project's full run, only the files concerned were run again, and their mutants replace the earlier ones: three files of
  `Mutate.Mtp`, the loading code of `Mutate.CSharp` and one file each of `Mutate.JavaScript` and `Mutate.Cli`. Identical mutants
  of one expression were joined as one there, so the real count can be a few higher. `Mutate.FSharp` was run again as a whole later
  that day, which counts 11 more killed mutants than an earlier version of this page.
- `Mutate.Tool` has only its start code, so only the tests that start the tool ran against it.

## The tests

| Test project | Tests |
| --- | ---: |
| `Mutate.Core.Tests` | 988 |
| `Mutate.Cli.Tests` | 977 |
| `Mutate.CSharp.Tests` | 690 |
| `Mutate.Mtp.Tests` | 481 |
| `Mutate.FSharp.Tests` | 223 |
| `Mutate.Dashboard.Tests` | 201 |
| `Mutate.JavaScript.Tests` | 158 |
| `Mutate.Python.Tests` | 133 |
| `Mutate.Rust.Tests` | 85 |
| `Mutate.Go.Tests` | 72 |
| **All** | **4,008** |

These are the tests of the runs above. The installs without an administrator were added after them, with 13 more tests in
`Mutate.Dashboard.Tests` (214 now). Their code is in `Mutate.Dashboard`, and it is not in the results above.

- **Integration tests** start the real thing on the small projects in `tests/fixtures`: whole runs of the tool in several languages,
  MSBuild and fsc, a dashboard on a real port, and test applications on Microsoft.Testing.Platform and VSTest.
- **Property tests** use CsCheck for C# (round trips, independence of order, agreement with a simple model) and FsCheck for the F#
  mutators. They also turn on the `property.*` mutators for the projects they test, so those mutants are in the numbers above.
- `tests/FakeProgram` stands in for `go`, `cargo`, `python`, `node` and the engines, and `tests/FakeTestApp` for a test host, so that
  every answer they can give is tested without a toolchain.

### Which system the tests ran on

| System | What ran | Result |
| --- | --- | --- |
| Linux x64 (Ubuntu, .NET 11) | Every test project, and all the mutation runs above | All pass, 3 skipped |
| Windows 11 x64 (.NET 11, and .NET 10 for `Mutate.Core.Tests`) | Every test project | All pass, 10 skipped (5 more on .NET 10) |
| macOS | Nothing: there was no Mac to run them on | Not known |

The Windows run came before the last few tests were added (three in `Mutate.Mtp.Tests` and `Mutate.JavaScript.Tests`, and more
checks in tests that were there), so those ran on Linux only.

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

Keep `--output` inside the repository: tests that look for `mutate.net.slnx` in the folders above them fail otherwise.
`Mutate.Runtime` targets one framework, so leave out `--property` for it; its tests are in `Mutate.CSharp.Tests`, and those of
`Mutate.Tool` in `Mutate.Cli.Tests`.

## The mutants that are left

Most change nothing that a caller could see, or only the time something takes. The ones that do change something are marked "not
equivalent", with what a test would need to see them.

### Mutate.Core

Equivalent on every platform:

- `PdfDocument.cs:240`, `Code`, string.indexof-to-lastindexof: `High.IndexOf(c)` => `High.LastIndexOf(c)`. Every character
  of `High` occurs once, except U+0000, which the condition before it excludes.
- `PdfReport.cs:174`, `Layout.Legend`, rel.gt-to-ge: `x + width - 14 > Right` => `>= Right`. It differs only when an entry
  ends exactly at 547.28 points. An entry ends at 34 + 26 n + 9 W / 1000 points (W: a sum of whole glyph widths, n: entries
  in the row, 1 to 4), and no whole W gives 547.28.
- `ProcessRunner.cs:80`, after a kill, statement.remove-expression: `await process.WaitForExitAsync(CancellationToken.None)`
  removed. The process tree is killed already; only the moment of the return differs, by a race.
- `RegexPatternMutations.cs:130`, rel.lt-to-le: `_position < pattern.Length` => `<=`, and `:305`, rel.ge-to-gt: `_position >=
  pattern.Length` => `>`. One more step on the NUL sentinel, which matches no case and changes no result.
- `RegexPatternMutations.cs:414`, `^\{(\d+)(,(\d*))?\}`, regex.quantifier-to-lazy (3): the closing brace fixes where every
  group ends, so lazy and greedy give the same groups.
- `TestFilter.cs:54`, `:273`, `:285`, property.algebra.swap-arguments (3): `new Or(a, b)` / `new And(a, b)` with the sides
  swapped. Both are commutative and their operands have no side effects.

Equivalent only on Linux, where these numbers come from (there was no mutation run on another system):

- `DiskSpace.cs:16`, property.algebra.swap-arguments: `OperatingSystem.IsWindows()` and `IsMacOS()` swapped; both false here.
- `MachineLoad.cs:17`, property.algebra.swap-arguments: the same swap in `BusyTime(IsWindows(), IsMacOS())`. The platform
  tests of `MachineLoadTests` see it on Windows and macOS.
- `NativeBinaries.cs:25`, conditional.to-true: `!OperatingSystem.IsWindows()` => `true`.

### Mutate.Mtp

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| ControlPage.cs:63 | statement.remove-void-call | Interlocked.MemoryBarrier() => nothing | Ordering between processes on x64; the hardware keeps the order of stores. |
| MtpHost.cs:252 | statement.remove-expression | TestNodesUpdated -= Collect => nothing | The handler goes on filling a dictionary nobody reads: memory only. |
| MtpHost.cs:290, TestHost.cs:105, VsTestHost.cs:153, 295 | statement.remove-void-call | Observe(task) => nothing | Only keeps the finalizer from raising UnobservedTaskException, a process-wide event at a time the GC picks. |
| MtpHost.cs:305 | statement.remove-void-call | KillProcess(pid) => nothing | DisposeAsync right after it makes the client kill the same process tree. |
| MtpHost.cs:313, 315 (3) | block.remove, remove-expression, configure-await-capture | ExitAsync and its 2 s limit => nothing / throws after it | The client kills the process right after the exit notice, and what the notice throws is swallowed. |
| MtpHost.cs:343 | statement.remove-void-call | _quickAck.Arm() on every update => nothing | Speed only, and not measurable here: the kernel stays in quick-ack mode after the one for the request (tried with 40 results in a row and with results 60 ms apart). |
| MtpTestRunner.cs:266 | rel.lt-to-le | overhead < 0 ? 0 => <= 0 ? 0 | 0 either way. |
| MtpTestRunner.cs:607 | property.parallel.check-then-act | _doubtful.TryAdd(id, false) | Two hosts losing the same mutant at once both write false. |
| PropertyTestInputs.cs:142 | firstordefault-to-lastordefault | parameter named "threads" | Parameter names are unique. |
| PropertyTestInputs.cs:249-251 (3) | bit.shr-to-ushr | z >> n => z >>> n | z is a ulong. |
| PropertyTestInputs.cs:258 | firstordefault-to-lastordefault | reference to System.Private.CoreLib | At most one reference has the name. |
| TUnitExplicit.cs:70 | firstordefault-to-lastordefault | overload with the test's signature | Signatures are unique in a type. |
| TestHost.cs:101 | statement.remove-expression | await timer.CancelAsync() => nothing | The delay's timer lives until the limit; the source is disposed right after. |
| TestProjects.cs:22 | null.coalesce-left | GetDirectoryName(dir) ?? dir => GetDirectoryName(dir) | Differs only for a project in the root of a drive, where a test may not write. |
| TestSandbox.cs:123, 138, 144 | string.to-empty | search pattern "*" => "" | .NET takes "" for "*". |
| TestSandbox.cs:126 (2) | conditional.to-true, bit.and-to-or | read-only check => always | Clearing the flag of a file that lacks it changes nothing. |
| TestSandbox.cs:178 | property.algebra.swap-arguments | CreateHardLinkW(link, existing) => swapped | Windows only; the test A_link_is_asked_from_the_system_there_is covers it there, but there was no mutation run on Windows. |
| VsTestHost.cs:118 | string.to-empty | "DOTNET_HOST_PATH" => "" | Differs only when the variable names another dotnet than the one on PATH; StartInfo is tested with each value. |
| VsTestHost.cs:151 | property.algebra.swap-arguments | WhenAny(accept, exited) => swapped | Matters only when both end before the call. |
| VsTestHost.cs:160 (2) | remove-expression, true-to-false | NoDelay = true => not | Speed only: each message is sent in one write, and the host answers before the next. |
| VsTestHost.cs:309, 311 (3) | conditional.to-false, interlocked-to-plain, remove-return | second dispose returns at once | A second pass fails at the closed socket and kills a process that is gone. The guard is there for a process id used again. |
| VsTestHost.cs:326 | statement.remove-expression | await _reading => nothing | The reader ends by itself once the socket is closed. |
| VsTestHost.cs:658 | assign.or-to-xor | length \|= part => ^= | The bits of the parts do not overlap. |
| VsTestHost.cs:670 | pattern.gt-to-ge | > MaxMessageBytes => >= | Differs only for a message of exactly 1 GiB. |

### Mutate.CSharp

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Architecture/ArchitectureEngine.cs:170 | linq.first-to-firstordefault | `type.Fields.First(f => !f.IsStatic)` => FirstOrDefault | IsImmutable already asked for such a field. |
| Architecture/ArchitectureEngine.cs:172 | linq.first-to-last, first-to-firstordefault | `t.Fields.First(f => f.Name == field)` => Last, FirstOrDefault | The field was read from the same type; its name is unique there. |
| Architecture/ArchitectureEngine.cs:333 | string.to-empty | `assembly + "\|"` => `assembly + ""` | Part of a key's text: every key of this mutator gets the same change, and the assembly name still separates them. The keys of other mutators start differently. |
| Architecture/ArchitectureEngine.cs:365, 376, 398 | conditional.to-true (2), statement.remove-expression | the `_declarations` and `_suppressions` caches | Speed: the same value is computed again. |
| Architecture/ArchitectureEngine.cs:441 | string.indexof-to-lastindexof | `field.IndexOf('>')` => LastIndexOf | A compiler-generated field name (`<Total>k__BackingField`, `<total>P`) has one `>`. |
| Architecture/ArchitectureEngine.cs:456 | linq.first-to-firstordefault | `type.Methods.First(m => m.HasBody)` | The callers only pass types that have a method with a body. |
| Architecture/ArchitectureTests.cs:33 | rel.ge-to-gt | `arguments >= 0` => `> 0` | A `(` at 0 leaves an empty name, which no test has. |
| Architecture/AssemblyModel.cs:18, 21, 24, 27 | initializer.empty-collection-expression-to-default (4) | `= []` | The only way to get a model sets all four properties. |
| Il/IlMutationEngine.cs:95, 96, 372 | linq.single-to-singleordefault (3) | looking up the runtime switch's members | The runtime switch always has exactly one of each. |
| Il/IlMutationEngine.cs:176, 189 | conditional.to-true, statement.remove-expression | the `documents` cache | Speed. |
| Loading/InputsCache.cs:264 | conditional.to-false | `GeneratorTypes.Count == 0` => `false` | Speed: running no generator returns the same code. |
| MutantGenerator.cs:72, 74 | conditional.to-false, statement.remove-continue | skip a mutator that has no enabled id | Speed: each candidate's id is checked again below. |
| MutantGenerator.cs:100 | statement.continue-to-break | a candidate without a place in the .razor file | All candidates of one call are parts of one node or have markup spans: none of them maps then. |
| MutantGenerator.cs:105 | conditional.to-false | `candidate.Original == node` => `false` | Speed: the same placeability is computed without the cached value. |
| MutantGenerator.cs:110 | statement.break-to-continue | node cannot be mutated: `break` => `continue` | Speed: the next candidates of such a mutator are for the same node, and refused the same way (no present mutator proposes the node and then a part of it). |
| MutantGenerator.cs:125 | statement.continue-to-break | no in-place shape: `continue` => `break` | No present mutator proposes a candidate with an in-place shape after one without. |
| MutantGenerator.cs:312, 314 | conditional.to-false, statement.remove-continue | "is a // comment" | Speed: the pattern starts with `^//\s*mutate`, which only such a comment matches. |
| MutantGenerator.cs:352 | rel.gt-to-ge | `suppressions.Count > 0` => `>=` | Speed: a lookup in an empty dictionary. |
| MutantKeys.cs:22 | conditional.to-true | the `members` cache | Speed. |
| MutationEngine.cs:61 | initializer.empty-collection-expression-to-default | `EquivalentMutants = []` | The only place that creates a result sets it. |
| MutationEngine.cs:151-153 | block.remove, statement.remove-expression (2) | warm-up of the references | Moves the time to another phase of --timings. |
| MutationEngine.cs:164, 220 | initializer.object-to-empty (2) | `new ParallelOptions { CancellationToken }` | Speed of a cancellation: the work of every file checks the same token. |
| MutationEngine.cs:230 | linq.firstordefault-to-lastordefault | options of the first tree | Roslyn requires the same language version and features in all trees; only that is used. |
| MutationEngine.cs:344 | conditional.to-true | "a dropped mutant is in this file" => `true` | Speed: placing the same mutants again gives the same tree. |
| MutationEngine.cs:449 | bool.true-to-false | `getInnermostNodeForTie: true` | With the outer node of a tie the branch is missed, and the member is compiled mutant by mutant instead, which blames the same mutant (speed). |
| MutationEngine.cs:454 | linq.firstordefault-to-lastordefault | nearest branch => outermost | Branches do not nest: a replacement holds no other mutant. |
| MutationEngine.cs:459 | linq.firstordefault-to-lastordefault | nearest member => outermost | Members do not nest once types and namespaces are left out. |
| MutationEngine.cs:469 | conditional.to-true, rel.gt-to-ge | `failing.Length > 0 ? failing : all` | A safety net for an error that only emit reports and the member's own diagnostics do not. No such error from a mutant is known; without the net the engine would stop there. Not proven equivalent. |
| MutationEngine.cs:498 | initializer.empty-collection-expression-to-default | no excluded id => id 0 | Ids start at 1. |
| MutationEngine.cs:500 | linq.first-to-last (2), first-to-firstordefault (2) | first site, its member | All placed sites are in one member, and there is at least one. |
| MutationEngine.cs:557 | linq.first-to-firstordefault | `node.Ancestors().First(...)` | Every mutated node is in a member (top-level statements are GlobalStatements, which are members). |
| Mutators/Blazor/ComponentMutator.cs:72 | linq.firstordefault-to-first | `node.Ancestors().FirstOrDefault(...)` | A return or arrow body is always in a member. |
| Mutators/StatementMutator.cs:206 | linq.first-to-firstordefault | the loop or switch around a `break` | A `break` that compiles is in one. |
| Mutators/Strong/OptionalArgumentMutator.cs:33 | pattern.gt-to-ge | `Arguments.Count: > 0` => `>= 0` | Speed: the loop over no arguments does nothing. |
| Mutators/Strong/ReturnValueMutator.cs:100 | bool.false-to-true | `_ => false` in ReturnsValue | Left are the bodies of constructors and destructors: a statement expression cannot be replaced by a value, and the placement guards refuse it. |
| Mutators/Strong/ReturnValueMutator.cs:161 | bool.true-to-false | anonymous types are unnamable | The type check refuses the replacement too. |
| Placement/MutantPlacer.cs:66 | conditional.to-false | `sites.Count == 0` | Speed: a visit that finds no site returns the same root. |
| Razor/RazorDocument.cs:204 | bool.false-to-true | `(-1, false)` | IsComponent is only read together with a tag that exists. |
| Razor/RazorDocument.cs:297 | rel.lt-to-le | `tag.Start < end` => `<=` | An opening and a closing tag cannot start at the same place (`<x`, `</`). |
| Razor/RazorDocument.cs:381 | rel.lt-to-le | `i < position` => `<=` | The character at the position is part of the attribute's name, never a quote or `<`. |

Mutants of the property.* mutators (on in this project because its tests use CsCheck):

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| Architecture/ArchitectureEngine.cs:225, 242, 248 | property.algebra.swap-arguments (3) | `Nested(a, b)` => `Nested(b, a)` | Nested is symmetric. |
| Architecture/ArchitectureEngine.cs:333 | property.algebra.swap-operands | `assembly + "\|"` => `"\|" + assembly` | Part of a key's text: the assembly name still separates the keys of this mutator, and those of others start differently. |
| Architecture/ArchitectureEngine.cs:328 | property.metamorphic.swap-statements | statements that add the reference and use it | Independent. |
| Architecture/ArchitectureEngine.cs:473, Loading/InputsCache.cs:303, TestFingerprints.cs:35, 38 | property.parallel.check-then-act (4) | GetOrAdd of a cache => check, then add | The value is a pure function of the key: made twice, it is the same (speed). |
| Architecture/ArchitectureTests.cs:63 | property.algebra.swap-arguments | `Replace('+', '.')` => `Replace('.', '+')` | Both sides of every comparison are normalized this way: all separators become one character either way. |
| Architecture/ArchitectureTests.cs:167 | property.metamorphic.swap-statements | two UnionWith | A union does not depend on the order. |
| Il/IlMutationEngine.cs:362 | property.metamorphic.swap-statements | setting OpCode, Operand | Independent. |
| Loading/InputsCache.cs:149 | property.metamorphic.swap-statements | two locals read | Independent. |
| Loading/ProjectLoader.cs:82 | property.parallel.remove-lock | `lock (warnings)` around the workspace's failure event | Needs MSBuild to report two failures at the same instant: no test can arrange that. Not equivalent, the lock is right. |
| MutationEngine.cs:204, 334, 404 | property.metamorphic.swap-statements (3) | two property sets | Independent. |
| Mutators/Property/AlgebraMutator.cs:58, 106, Mutators/Property/MetamorphicMutator.cs:28 | property.algebra.swap-arguments (3) | `AreEquivalent(a, b)` => `(b, a)` | Symmetric. |
| Placement/MutantPlacer.cs:152 | property.algebra.swap-arguments | kind and data of the site annotation of an in-place mutant | The annotation is only read to blame a mutant for a broken flow, and in-place shapes never break it (the guards see to that). |
| Placement/MutantPlacer.cs:175 | property.algebra.swap-arguments | kind and data of a statement's branch annotation | Without it the member is compiled mutant by mutant, which blames the same one (speed). |

### Mutate.FSharp

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| FSharpLanguageModule.cs:216 | bool.false-to-true | ParseFile(..., cache: false) => true | The compiler service's parse cache: it is keyed by the text, so the tree is the same. Memory only. |
| FSharpMutantFinder.cs:71 | initializer.empty-collection-expression-to-default | _multiLineStrings = [] => a list with one default item | The item (0, 0) stands for a string on line 0. The check needs its last line to be after a candidate's first, and lines count from 1. |
| FSharpMutantFinder.cs:295 | string.empty-to-filled | _builders.GetValueOrDefault(computation, "") => "mutate.net" | Any text that is not a known builder means "unknown builder". It is only compared with the known names. |

### Mutate.Cli

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| CliApp.cs:1093 | bool.true-to-false | `IgnoreInaccessible = true` => `false` | Not equivalent. It is seen only by a user whom folder permissions stop, and these runs were made as root. `A_folder_that_may_not_be_opened_is_passed_over` kills it when the tests run as an ordinary user on Linux, which was checked by hand. |
| StrykerConfig.cs:536 | bool.true-to-false | `IgnoreInaccessible = true` => `false` | The same, killed by the same test. |
| SolutionRun.cs:528 | string.to-empty | "csharp" => "" | Only changes SchedulerOptions.AddWhenIdle: whether hosts are added at the start or after the coverage pass, which depends on how busy the machine is. The code is gone since preview8. |
| StepReporter.cs:72 | statement.remove-expression | await heartbeat => nothing | A race only: the heartbeat is cancelled already, and its lines and the "finished" line share one lock. |
| TestSuggestions.cs:342 | string.empty-to-filled | "" => "mutate.net" | The text is only searched for declarations (class Name); neither has one. |
| TestSuggestions.cs:347 | regex.quantifier-to-lazy | \s+ => \s+? | A capital letter must follow, so both take all the white space. |

### Mutate.Dashboard

- `DashboardApp.cs:41`, statement.remove-expression: `builder.Services.AddWindowsService(o => o.ServiceName = ServiceCommand.ServiceName);` => `{ }`.
  Survives everywhere but in a process that Windows' service control manager started: `AddWindowsService` checks that itself and does nothing otherwise. It is not equivalent in production, only out of reach of a test run. (Its Linux counterpart, `AddSystemd`, is covered by a test that starts the program as systemd does.)

### Mutate.Runtime

| File:line | Mutator | Original => replacement | Reason |
|---|---|---|---|
| MutantControl.cs:148 | statement.remove-return | `return;` => nothing (StartCoverage with a page) | It then also clears `s_hits` and sets `s_capture`, which are never read while a page is attached, and a page is never detached. |
| MutantControl.cs:205 | logic.and-to-or | `i < hits.Length && next < count` => `\|\|` | `next` reaches `count` exactly at the last hit, before `hits.Length`; the loop then runs to the end over zeroes. Differs only when another thread records or clears hits meanwhile. |
| MutantControl.cs:205 | rel.lt-to-le | `i < hits.Length` => `<=` | `next < count` ends the loop first (same exception as above). |
| MutantControl.cs:205 | rel.lt-to-le | `next < count` => `<=` | It goes on over zeroes until `i < hits.Length` ends it. |
| MutantControl.cs:247 | property.metamorphic.swap-statements | `page[5] = limit;` and the write of `page[6]` swapped | Independent writes; the runner reads both after the run. |
| MutantControl.cs:262 | conditional.to-false | `!File.Exists(path)` => `false` | Opening the file throws then, and the catch below returns null too. The check spares every program that runs without a page an exception. |
| MutantControl.cs:263 | block.remove | `{ return null; }` => nothing | As above. The last run counts it as killed, by a timing test that failed by chance. |
| MutantControl.cs:274 | arith.plus-to-minus | `pointer + view.PointerOffset` => `-` | The view starts at offset 0, so PointerOffset is 0. |
| MutantControl.cs:275 | conditional.to-true, rel.ge-to-gt | `capacity >= ControlHeaderSize` => `true`, `>` | A file of 32 bytes or fewer is refused by the next condition either way (a mapped view is at least one memory page, so the read is safe). |
| MutantControl.cs:276 | rel.lt-to-le | `capacity < ControlHeaderSize` => `<=` | A page of exactly 32 bytes has no counters: the last condition refuses it too. |
| MutantControl.cs:278 | property.metamorphic.swap-statements | ReleasePointer and Dispose of the view swapped | The handle counts references: the view is unmapped at the second of the two, whichever it is. |
| MutantControl.cs:350, 356 | async.configure-await-capture | `task.ConfigureAwait(false)` => ResumeOnCapturedContext (2) | That mutant waits for the task and then fails with the very exception the next line throws. (That code is gone: the mutant is stricter now.) |
| MutantControl.cs:387, 393 | async.configure-await-release | `task.ConfigureAwait(true)` => ResumeOffCapturedContext (2) | Reached only when nothing is captured, where that helper returns `task.ConfigureAwait(true)` itself. |
| MutantControl.cs:434 | bool.true-to-false | `release.TrySetResult(true)` => `false` | The task is handed out as a plain Task: nobody sees its value. |
| PropertyMutants.cs:51 | rel.lt-to-le | `Increment(ref s_inside) < 2` => `<=` | The second thread enters the wait loop, whose own condition ends it at once. |
| PropertyMutants.cs:55 | rel.lt-to-le | `Volatile.Read(ref s_inside) < 2` => `<=` | The first thread may wait to the end of its window instead of less; the second one has read its value either way. The original sees the second thread for some nanoseconds only, so it often waits as long. |
| PropertyMutants.cs:55, 187, 264 | rel.lt-to-le | `Stopwatch.GetTimestamp() < end` (and `- now < extra`) => `<=` | One tick of the clock. The last run counts the one in line 264 as killed, by a timing test that failed by chance. |
| PropertyMutants.cs:57, 189 | statement.remove-void-call | `Spin(ref spin);` => nothing (2) | The loop then polls without pausing: same end, same result. |
| PropertyMutants.cs:66 | block.remove | body of Spin => nothing | As above. |
| PropertyMutants.cs:67 | conditional.to-true, conditional.negate, rel.ge-to-lt | `spin.Count >= 18` => `true`, `!(...)`, `<` | Resets the spinner on (nearly) every round, so it pauses a little less. |
| PropertyMutants.cs:67 | rel.ge-to-gt | `>= 18` => `> 18` | SpinWait sleeps from 20 on: both reset before that. |
| PropertyMutants.cs:72 | statement.remove-void-call | `spin.SpinOnce();` => nothing | Polls without pausing. |
| PropertyMutants.cs:259 | rel.gt-to-ge | `Add(...) > Frequency * 5` => `>=` | One tick out of five seconds. |
