# mutate.net

**A fast, cross-platform, polyglot mutation testing tool for .NET, JavaScript/TypeScript, Python, Go and Rust.**

It finished the C#, Rust and Go [samples](docs/benchmarks.md) several times faster than Stryker.NET, cargo-mutants and Gremlins (which needs a memory limit for the large Go one), and takes
[about as long as Mutato](docs/benchmarks.md#next-to-mutato), a new C# and F# tool, with over half as many mutants again. On mutate.net's own code
[Mutato was faster](docs/comparison.md#three-tools-on-mutatenets-own-code), with about half as many mutants. It places every mutant in the code at once, runs only the tests that cover
each mutant, keeps test hosts warm and reuses results across runs. C# is built on Roslyn, F# on FSharp.Compiler.Service; JavaScript and
TypeScript (with every test runner StrykerJS supports) on oxc, in Rust, with Babel as the fallback; Rust on syn and cargo; Go on go/types;
[Python](docs/python.md) on tree-sitter and pytest. New and **experimental** are [Java](docs/java.md), [C and C++](docs/c-and-cpp.md) and [PHP](docs/php.md),
which share one engine on tree-sitter, and hand-written [assembly](docs/assembly.md). All of them sit behind the same language-neutral core and the same command.

> **Status: 1.0.0-preview8 is the newest release.** [Its release notes](docs/release-notes/1.0.0-preview8.md) list what is new, such as Java, C, C++, PHP,
> assembly, `.runsettings`, Razor Pages and several projects in one run. [The milestones](docs/milestones/README.md) show what comes next.
>
> mutate.net loads a C# project, compiles every
> mutant into one assembly, records which tests reach each mutant, and runs only those tests against it in warm
> test hosts, on Microsoft.Testing.Platform (MTP; xUnit v3, MSTest, NUnit or TUnit) or on VSTest
> (any framework with an adapter, such as xUnit v2, NUnit and MSTest). It finds out by itself which one a project uses.
> JavaScript and TypeScript projects run on warm Vitest or Jest processes, or on
> Mocha, Jasmine, Karma, Cucumber, Tap or any test command: point `--project` at a `package.json`.
> Rust packages build their tests once and run each test binary per mutant: point it at a `Cargo.toml`.
> Go modules do the same with `go test -c`: point it at a `go.mod`.
> Python projects run on warm pytest workers: point it at a `pyproject.toml`.
> Experimental: Java projects (Maven or Gradle, with JUnit or TestNG) run on warm JVMs, C and C++ projects (CMake) run the test programs CTest
> lists, and PHP projects run in one warm PHPUnit process that forks for each mutant: point it at a `pom.xml`, `build.gradle`, `CMakeLists.txt` or `composer.json`.
> Hand-written [assembly](docs/assembly.md) (GNU assembler and NASM) in CMake projects is mutated along with the C and C++.
> Compiled WebAssembly modules (Rust, C, C++) are mutated without their sources being built again: name them with [`--wasm`](docs/wasm.md).
> So are test programs in machine code (Rust, C, C++, Go; Linux, Windows and, not tested on a Mac, macOS; experimental), with [`--native`](docs/native.md),
> and C, C++ and Rust in LLVM IR while their own build compiles them (Linux and macOS, experimental), with [`--llvm`](docs/llvm.md).
> F# projects compile their mutants with the project's own fsc and run on the same test hosts: point it at an `.fsproj`.
> See [docs/milestones/m4.md](docs/milestones/m4.md), [m5](docs/milestones/m5.md), [m7](docs/milestones/m7.md), [m8](docs/milestones/m8.md) and [m9](docs/milestones/m9.md).

## Install

mutate.net ships on NuGet as the `dotnet-mutate` .NET tool (needs the .NET 10 or .NET 11 runtime). The package
carries the native engines for Windows x64, Linux x64/arm64 and macOS x64/arm64 (Go also on Windows arm64).

```powershell
dotnet tool install --global dotnet-mutate --prerelease
dotnet mutate run --project src/Bank.Domain/Bank.Domain.csproj
```

Or per repository: `dotnet new tool-manifest`, then `dotnet tool install dotnet-mutate --prerelease`.

The standalone installers need no .NET to run mutate.net and let you pick the languages, test runners, test frameworks,
reporters and other tools you want, and the [dashboard](docs/dashboard.md), which also has installers of its own. They are files of the
[GitHub release](https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview8):

| | mutate.net | Only the dashboard |
| --- | --- | --- |
| Windows | `mutate-net-<version>-win-x64-setup.exe`, or the `.msi` | `mutate-dashboard-<version>-win-x64-setup.exe` (for you, or as a Windows service), or the `.msi` |
| Debian, Ubuntu | `mutate-net-standalone_<version>_amd64.deb` or `_arm64.deb` | `mutate-dashboard_<version>_amd64.deb` or `_arm64.deb` |
| macOS 15+ | `mutate-net-<version>-osx-arm64.pkg` or `-osx-x64.pkg` | `mutate-dashboard-<version>-osx-arm64.pkg` or `-osx-x64.pkg` |
| Linux, macOS, without root | `curl -fsSL https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.sh \| sh` | The same with `\| sh -s -- --dashboard` |
| Any system, PowerShell | `irm https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.ps1 \| iex` | `irm https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install-dashboard.ps1 \| iex` |

- [Installation guide](build/installers/installation_guide.md): which file you need, and how to install, upgrade and remove it on each system.
- [Installer commands](build/installers/commands.md): every argument, for silent installs, chosen parts, the dashboard, offline machines and more.

**Known limitation:** the macOS `.pkg` files have not been tested on a Mac and are not signed by Apple, so macOS blocks them until you
allow them under System Settings > Privacy & Security. The Windows installers are not code-signed either, and SmartScreen can warn.

These commands work once each package is in its package manager, which none is yet:

| | Command |
| --- | --- |
| Windows | `winget install RafsanulHasan.MutateNet` (some languages: `--custom "/COMPONENTS=csharp,js"`) |
| Debian, Ubuntu | `sudo apt install mutate-net`, after [adding the repository](docs/installation.md#debian-and-ubuntu) (some languages: `mutate-net-csharp mutate-net-js`) |
| macOS, Linux | `brew install rafsanulhasan/mutate/mutate-net` (some languages: `--without-rust`) |
| JavaScript/TypeScript projects | `npm install --save-dev mutate-net`, then `npx mutate-net` |

Only apt and the `.deb` files need an administrator. [docs/installation.md](docs/installation.md) has every way to install, the components and the unattended switches.

Releases are published by the [Release workflow](.github/workflows/release.yml) with nuget.org Trusted Publishing
(no stored API key): push a `v*` tag or run it by hand. To build the package locally, run `build/pack.sh`
(it cross-builds the engines for every platform; see the script for what it needs), then [`build/installers/build.sh`](build/installers) for the
standalone packages. [docs/publishing-installers.md](docs/publishing-installers.md) covers publishing those.

## Quick start

Requires the .NET 10 or .NET 11 runtime. The repository builds with the .NET 11 SDK (pinned in `global.json`).

```powershell
dotnet build mutate.net.slnx
dotnet run --project src/Mutate.Tool -f net11.0 -- run --project samples/Calculator/csharp/Calculator
```

Output:

```text
...
Report            .mutate/mutate-report.json
Report            .mutate/mutate-report.html

Mutants   605: Killed 91.4% (553) · Hit limit 6.8% (41) · Survived 1.8% (11) · No coverage 0%
Not counted as mutants: Compile error 0
Score     98.2% ✅ good: at or above high 80% (covered code: 98.2%)
Threshold high 80% · low 60% · break off: passed
```

A run ends with one more line, the line, branch and method coverage of the same tests, and the reports show it for every file. It works in all
languages; where a language's tools cannot tell a figure (branches in Go and Rust), the report says so: see [docs/code-coverage.md](docs/code-coverage.md).
`--no-code-coverage` turns it off.

Test projects are found automatically (the test projects that reference the one being mutated) or given with
`--test-project`. Each run also writes an HTML report (`--reporter json,html,markdown,stryker,toon,pdf` picks the formats;
`stryker` writes `mutation-report.json` in Stryker's [mutation-testing-report-schema](https://github.com/stryker-mutator/mutation-testing-elements/tree/master/packages/report-schema),
for any language, so Stryker's HTML viewer, dashboard and other tools can read it; `toon` and `pdf` are described
under [TOON and PDF reports](#toon-and-pdf-reports)) and
a result cache: the next run reuses a mutant's verdict when the mutant and the tests that cover it are
unchanged, helpers and packages included, and `--since <git-ref>` tests only what changed. See [docs/milestones/m3.md](docs/milestones/m3.md). `--no-test` stops after building the mutated assembly. Loading the project takes about 2 s
the first time; repeat runs reuse cached compiler inputs. Pass `--no-cache` to force a full load.

### Incremental file

The result cache lives in `.mutate` on one machine. `--incremental` also keeps the verdicts in
`mutate-incremental.json` beside `mutate.json` (`--incremental-file <path>` or `"incrementalFile"` picks another
place), a portable file you commit or keep in a CI cache, so another machine or a fresh clone reuses them, like
Stryker.NET's `--with-baseline` and StrykerJS's `--incremental`. It holds only project-relative paths, content
hashes and test names, sorted and with `\n` line endings, so it diffs well. A verdict is reused while the mutant's
code (its stable key) and everything the tests that cover it depend on are unchanged: in C# and F# the code they reach, in the other languages all
files of the project; packages, tools and settings in all of them. `--force` retests everything
and still writes a fresh file. The run prints how many verdicts it reused and tested, and each mutant in
`mutate-report.json` says `"reused": true` or `false`. Details, what is not seen, the file format
and GitHub Actions examples (actions/cache, or committing the file): [docs/incremental.md](docs/incremental.md).

```powershell
dotnet mutate --incremental            # reads and updates mutate-incremental.json
dotnet mutate --incremental --force    # retests every mutant, writes a fresh file
```

For JavaScript or TypeScript (Node.js 22.12+, with Vitest 5+ or Jest 30+ in the project; from preview7 also
Mocha 8.2+, Jasmine 4+, Karma, Cucumber 9+, Tap or any test command). The runner is found from `package.json`; the
options and limits of each are in [docs/javascript-test-runners.md](docs/javascript-test-runners.md).

```powershell
cd samples/Calculator/typescript
npm ci
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project .
```

For Rust (cargo on the PATH or in `~/.cargo/bin`):

```powershell
cd samples/Calculator/rust
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project .
```

For Rust, C or C++ compiled to WebAssembly (nothing but the module, with debug information; see [docs/wasm.md](docs/wasm.md)):

```powershell
cd samples/Calculator/rust
$env:CARGO_PROFILE_TEST_OVERFLOW_CHECKS = "false"
cargo test --no-run --target wasm32-wasip1
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --wasm "target/wasm32-wasip1/**/*.wasm"
```

For a compiled test program in machine code (Linux or macOS on x64 or Arm64, Windows on x64, with debug information; see [docs/native.md](docs/native.md)):

```sh
cd samples/Calculator/rust
CARGO_PROFILE_TEST_OVERFLOW_CHECKS=false cargo test --no-run
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --native "target/debug/build/calculator/**/*-*"
```

For the LLVM IR that a cargo or clang build makes (Linux and macOS; Rust needs `rustup component add llvm-tools`; see [docs/llvm.md](docs/llvm.md)):

```sh
cd samples/Calculator/rust
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --llvm "cargo test --no-run"
```

For Go (Go 1.24 or later):

```powershell
cd samples/Calculator/go
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project .
```

For F# (an `.fsproj` with F# or C# test projects; see [docs/fsharp.md](docs/fsharp.md)):

```powershell
cd samples/Calculator/fsharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project Calculator
```

For Python (3.10 or later, with pytest in the project's `.venv` or in the `python` on the PATH; `MUTATE_PYTHON`
picks another):

```powershell
cd samples/Calculator/python
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project .
```

For Java, C, C++ and PHP (all experimental): a JDK 11 or later with Maven or Gradle ([docs/java.md](docs/java.md)); CMake 3.15 or later
with a compiler ([docs/c-and-cpp.md](docs/c-and-cpp.md)); PHP 8.1 or later with PHPUnit 9 or later ([docs/php.md](docs/php.md)):

```powershell
cd samples/Calculator/java          # or c, or cpp; in php, run composer install first
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project .
```

### VSTest projects

A test project without a Microsoft.Testing.Platform entry point (`Microsoft.NET.Test.Sdk` and an adapter, as most
xUnit v2, NUnit and MSTest projects are) runs on VSTest, with no option to set. mutate.net starts the `testhost` in
the project's output itself and keeps it open, so mutants are switched in a warm process there too. It needs
Microsoft.NET.Test.Sdk 17.0 or later. Data collectors and loggers do not run. Tests marked explicit are left out, as in
`dotnet test`. A project's [`.runsettings` file](docs/runsettings.md) is used.

```powershell
cd samples/Bank/csharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project src/Bank.Domain -t tests/VSTest/Bank.Domain.XunitV2.Tests
```

### JavaScript test runners

mutate.net runs JavaScript and TypeScript tests with every runner StrykerJS supports: Vitest and Jest, and from
preview7 also Mocha, Jasmine, Karma (including Angular's `ng test`), Cucumber, Tap (node-tap, `node:test`, tape) and,
for anything else, a test command. `package.json` decides which one; these options override it:

```powershell
dotnet mutate --project web/payments/package.json --test-runner cucumber                 # when the project has several
dotnet mutate --project web/payments/package.json --test-runner-config test/.mocharc.json # the runner's own config file
dotnet mutate --project web/payments/package.json --test-node-args "--import tsx"        # Node.js options for the test processes
dotnet mutate --project web/payments/package.json --test-runner tap --test-files "test/*.test.js"
dotnet mutate --project web/payments/package.json --test-command "npm run test:unit"     # any command: every mutant runs it whole
```

All but Tap and the test command keep their processes warm between mutants and have per-test coverage. Versions,
mutate.json names and limits: [docs/javascript-test-runners.md](docs/javascript-test-runners.md).

### TUnit projects

TUnit projects need no option either. Tests marked `[Explicit]` are left out, as in a normal TUnit run. A test runs
together with the tests it depends on (`[DependsOn]`), and a mutant that fails one of those is killed. TUnit's own
HTML, JSON, JUnit and GitHub reports are switched off while mutants run. The Bank's `Bank.Domain`
takes 37.0 s with its TUnit tests and 35.0 s with the same tests in xUnit v3; see [docs/benchmarks.md](docs/benchmarks.md#one-project-every-kind-of-net-test).

```powershell
cd samples/Bank/csharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project src/Bank.Domain -t tests/Bank.Domain.TUnit.Tests
```

### Blazor components (bUnit)

Blazor projects need no setup: `.razor` files are mutated, both their C# and their markup, and bUnit tests run like any
others. The `blazor.*` mutators remove an event handler, a component parameter, child content, an `@expression` or a
dynamic attribute, make `@bind` one-way, skip an `EventCallback` or a requested render, and force `ShouldRender`. Mutants are
reported at their place in the `.razor` file, and `@* mutate-disable-next-line *@` leaves a line out. If your
`mutate.json` lists only `**/*.cs`, add `**/*.razor`. See [docs/blazor.md](docs/blazor.md).

```powershell
cd samples/Bank/csharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project src/Bank.Operations
```

### `.runsettings` files

C# and F# tests run with the `.runsettings` file that their project names (`RunSettingsFilePath`), as in `dotnet test`. `--runsettings <file>`
(or `--settings`; `"runSettings"` in mutate.json) gives one for every test project, and `--runsettings none` uses none:

```powershell
dotnet mutate --runsettings ci.runsettings
```

Its environment variables, `TestCaseFilter`, `TestRunParameters` and the sections of MSTest, NUnit and xUnit v2 apply. See
[docs/runsettings.md](docs/runsettings.md) for what does not.

### Razor Pages and MVC views

`.cshtml` files are mutated too, C# and markup, and tested by asking the page over HTTP (`WebApplicationFactory`). The
`razorpages.*` mutators remove an `@expression`, a partial view, a section or a dynamic attribute, render an element without
its tag helpers (a form loses its action, a link its address), and change how a page handler answers: no redirect after a post,
the page instead of `NotFound()`. If your `mutate.json` lists only `**/*.cs`, add `**/*.cshtml`. See
[docs/razor-pages.md](docs/razor-pages.md).

```powershell
cd samples/Bank/csharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project src/Bank.BackOffice -t tests/Bank.BackOffice.Tests
```

### MAUI, browser WebAssembly and several target frameworks

mutate.net mutates the target framework that your tests load. A MAUI app needs `net11.0` among its frameworks, as for any unit test;
its shared code is then mutated on Windows and Linux, and code for Windows with tests for the Windows framework. Tests that need an Android, iOS or Mac
Catalyst device do not run. Test projects for `net11.0-browser` run inside WebAssembly, under Node.js. `--framework net10.0
--framework net11.0` (or `all`) tests several frameworks in one report. See [docs/platforms.md](docs/platforms.md).

### Choosing tests

For C# and F#, `--test-filter <expr>` (Stryker's name `--test-case-filter` works too; `"testFilter"` in mutate.json) runs only the
tests it selects, in the coverage pass and so for every mutant: mutants that only unselected tests reach become
`NoCoverage`. It takes the syntax of `dotnet test --filter`, and mutate.net evaluates it itself against the tests the
host discovers, so it means the same for every test framework, on Microsoft.Testing.Platform and on VSTest:

```powershell
dotnet mutate --test-filter "FullyQualifiedName~Bank.Application.Tests.Savings"
dotnet mutate --test-filter "Category=Fast&FullyQualifiedName!~Integration"
dotnet mutate --test-filter "(ClassName=Bank.Application.Tests.Savings.SavingsCalculatorTests|Name~Interest)&FullyQualifiedName!~Validator"
dotnet mutate --test-filter "Bank.Application.Tests.Savings.*,Bank.Application.Tests.Payments.*"
```

Operators are `=`, `!=`, `~` (contains) and `!~`; conditions combine with `&` (binds first), `|`, parentheses and
`!( )`. Properties: `FullyQualifiedName` (namespace, class and method), `Name` (display name or method),
`DisplayName`, `ClassName`, `Category`/`TestCategory` (xUnit `[Trait("Category", ...)]`, MSTest `[TestCategory]`,
NUnit `[Category]`), and any trait name. Comparisons ignore case; a value after `=` may use `*` and `?`, and `\`
escapes `( ) & | = ! ~`. A term with no operator matches the fully qualified name (a wildcard pattern, or a part
of it), and such terms may be listed with commas. A filter that selects no test stops the run with exit code 2.

Large suites: the coverage pass runs the tests in batches, one request per batch, on every host at once, and prints
how far it got; the mutants then print done/total with the time left. In a suite of up to 256 tests each test's
coverage is its own; in a larger one, tests sorted by name share a batch's coverage (at most 100 to a batch, about
256 batches), so a mutant may run some neighbouring tests more than it needs. Some frameworks find every test again for each run request, so a
request costs time in proportion to the whole suite; a filter shortens the coverage pass, but each mutant still pays
that once. Since preview8 xUnit v3 on Microsoft.Testing.Platform looks only through the test classes that are needed. See [docs/performance.md](docs/performance.md#large-test-suites).

### Phase timings, test stages and host count

`--timings` (`"timings": true`) prints where the run spent its time: the build, load, emit, coverage and mutant
phases, then what the test hosts did (start-ups, discovery, coverage requests, killed and surviving mutants, summed
over hosts), with hints on the biggest costs. The JSON report's `phases` always carry the same figures.

A mutant's covering tests run fastest first, in up to `--test-stages` (`"testStages"`, default 3) run requests: a
first request of the fast tests, then slower ones only when nothing failed. A mutant a unit test kills no longer
waits for the integration tests that also cover it. `--test-stages 1` sends one request per mutant. Tests that already killed mutants in
the same file go first, and static mutants start with the tests that reach the rest of their file
([how](docs/performance.md#the-tests-that-matter-first)).

C# and F# runs start one test host per logical core (at most 16) instead of one per two, and when the coverage pass finds
the hosts leaving cores idle (tests that wait on I/O, delays or locks) they raise it, up to three times the cores (at most
24); they also add hosts while mutants run. Runs in the other languages start with half the cores, look at the cores every second while mutants run and add
processes when cores sit idle, up to twice the cores; JavaScript/TypeScript gets at most one per core. None is added when memory is over 70%
full. An explicit `--concurrency` is kept as given, unless C# or F# test hosts [do not fit in memory](docs/performance.md#little-memory). See [docs/performance.md](docs/performance.md#enterprise-solutions).

### Stopping a run

Ctrl+C (or SIGTERM) ends a run in order: it keeps the verdicts it reached, writes the reports, deletes its work folder and exits with code 4. The next run
tests only the rest. See [docs/budgets.md](docs/budgets.md#a-run-that-is-stopped).

### Mutant and time budgets

`--max-mutants <n>` (`"maxMutants"`) tests at most n mutants, picked across files and mutator groups. The same
code gives the same picks on every run. `--time-budget <time>` (`"timeBudget"`: `90s`, `5m`, `1h30m` or seconds)
starts no new mutant once the mutant phase has run that long. Mutants a budget leaves out are `Ignored` ("Not
tested: ...") and out of the score. Reused verdicts and uncovered mutants do not use the budget. The run is
reported as incomplete: an `INCOMPLETE` line in the summary, `"incomplete": true` with the reason and the untested
count in mutate-report.json, and exit code 4. With `--incremental`, budgeted runs one after another cover the
whole code base. See [docs/budgets.md](docs/budgets.md).

### Kill confirmation

`--confirm-kills` (`"confirmKills": true`) runs each test that killed a mutant again on the original code, in a fresh
process, `--confirm-runs` times (default 2). A kill whose test passes there is confirmed (`"killConfirmed": true` in
the report). A test that fails there is flaky: each mutant it killed is tested again without it, and survives if no
other test kills it. The summary's `Confirmed` line and the report's `flakyTests` name the flaky tests. See
[docs/kill-confirmation.md](docs/kill-confirmation.md).

### Code with threads

A mutant that only matters when two threads meet at the wrong moment is found by luck. In C# and F#, a survivor in code with locks, atomic operations or shared collections is
tested once more, with pauses at the mutant, and counts as killed only when a test fails twice and the same tests pass with the pauses and the original code. See [docs/racing-tests.md](docs/racing-tests.md).

### Checking the verdicts

`--audit <percent>` (`"audit"`) tests a share of the mutants again after the run, every one with all tests in a fresh process, and reports those that end
differently. Its sample has mutants of every outcome and verdicts reused from earlier runs. It changes no verdict and no score. See
[docs/audit.md](docs/audit.md).

### Suggested tests for survivors

`report suggest-tests` asks Claude for a test that would kill each surviving (then uncovered) mutant of an existing
report and writes the drafts to `.mutate/suggested-tests.md`: a sentence on which input tells the original from the
mutant, and the test, in the style of an existing test file it finds next to the code. It is opt-in and the only
command that sends code anywhere: the mutant, its source file and that test file go to the Claude API.
`--dry-run` writes the prompts instead, so you can see what would be sent.

```powershell
ant auth login   # or set ANTHROPIC_API_KEY, ant CLI: https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart
dotnet mutate report suggest-tests --max-suggestions 10        # default model claude-opus-5-6; --model to change
dotnet mutate report suggest-tests --mutant 42 --dry-run
```

See [docs/suggested-tests.md](docs/suggested-tests.md).

### Architecture tests (C#)

Tests that use NetArchTest or ArchUnitNET get mutants of their own: `arch.*` mutants break one design rule each (the
application uses the infrastructure, a service is no longer sealed, a mutator becomes public), so a rule that is missing,
or that matches no type any more, shows up as a survivor. The tests are found on their own; `--architecture-tests <expr>`
(`"architectureTests"`, same syntax as `--test-filter`) adds rules written with plain reflection, and
`--exclude-mutator arch.*` turns the mutants off. They run against the original assembly, never the one with mutate.net's
switch in it, at about 0.26 s per mutant. See [docs/architecture-tests.md](docs/architecture-tests.md).

```powershell
cd samples/Bank/csharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project src/Bank.Application -t tests/Bank.Architecture.Tests
```

### Static mutants

A static mutant sits in code that runs once per process, while it starts or loads the code: C# static constructors,
static field and property initializers and `[ModuleInitializer]` methods; F# module-level values, `static let` and
`static member val`; JavaScript/TypeScript top-level module code; Python import-time code; Go package-level
variable initializers and `init` functions. Per-test coverage cannot say which test needs it, so mutate.net runs
every test against it, in a fresh process with the mutant active from the start. For a static field or property with an initializer in C# and F#, only the tests that
read it run (since preview8). Such mutants are marked `"static": true` in mutate-report.json (and in the Stryker report), tagged in the
HTML and Markdown reports, and counted in the summary (`Static    3 static mutants ...: 3 tested against every
test, 2.1 s of test time`). `--ignore-static` (`"ignoreStatic": true`) skips them, as StrykerJS's `ignoreStatic`
does: they become `Ignored` ("static mutant (--ignore-static)") and leave the score. See
[docs/static-mutants.md](docs/static-mutants.md).

### Several projects and test projects

`--project` and `--test-project` can be repeated and take globs (`"projects"` and `"testProjects"` in `mutate.json`):

```powershell
dotnet mutate --project src/Bank.Domain --project src/Bank.Application        # their test projects are found
dotnet mutate --project tests/Bank.Architecture.Tests                         # every project this test project references
dotnet mutate --project src/Bank.Application -t tests/Bank.Application.UnitTests -t tests/Bank.Application.IntegrationTests
dotnet mutate --project "src/**/*.csproj" --project "!src/Bank.Api/**" --project web/payments/package.json
```

Each test project runs once, for all the projects it references, and one report and one score cover everything, in any mix of
languages. See [docs/several-projects.md](docs/several-projects.md).

### Solution-wide runs

To mutate a whole solution (as Stryker.NET's `--solution`), pass it instead of a project:

```powershell
dotnet mutate run --solution Bank.slnx         # or --project Bank.slnx, or "solution" in mutate.json
dotnet mutate run --solution Bank.slnx --project-filter "src/**" --project-filter "!**/Bank.Api.csproj"
```

Run from a folder that holds one `.sln` or `.slnx` and no single project, `dotnet mutate` picks the solution by
itself. Every C# and F# project that is not a test project (IsTestProject, a test framework or MTP package, or a name ending
in `.Tests` or `.Test`) is mutated, and each runs the test projects that reference it, directly or through another project.
The solution is built once; projects load through one MSBuild workspace and get their own mutant ids, so a test
project that covers several projects loads all their mutated assemblies in one sandbox and starts, discovers and
runs its coverage pass once, and every test project shares one pool of warm hosts within `--concurrency`. One report
(json, html, markdown, stryker, toon, pdf) lists every project. A project that fails (it does not compile, or its tests fail
before mutation) is recorded in the report's `errors` and makes the run exit with 1, while the other projects still
run; `--break-at` applies to the overall score.

Score thresholds work as in Stryker: `--threshold-high` (default 80) and `--threshold-low` (default 60) set where a
mutation score is good (✅ at or above high), a warning (⚠ between) or bad (❌ below low), and `--break-at <score>`
(`-b`; default 0, off) makes a run whose mutation score is below it exit with code 3. Set them on the command line
(`dotnet mutate --threshold-high 85 --threshold-low 70 --break-at 60`) or as `"thresholds"` in `mutate.json`; the
command line wins. The console summary, the HTML and Markdown reports and `mutate-report.json` all show the thresholds
in effect, whether the score passed, and each outcome (killed, survived, no coverage) as a count and a percentage of all
mutants. **A timeout or hit limit counts as killed once a second look with higher limits confirms it.** If every test passes in the second look, the
mutant survived; without a clear answer it is *unconfirmed*, and outside the score like compile errors, runtime errors and ignored mutants, which every report shows
on their own. See [docs/loop-detection.md](docs/loop-detection.md#the-second-look-killed-survived-or-unconfirmed), also for what to check when you come from preview8. The HTML report draws the score against the thresholds
and the outcomes as a stacked bar, for the run and for each file. Exit codes: 0 success, 1 the run failed, 2 bad
arguments or config, 3 score below `--break-at`, 4 the run is incomplete (stopped, or a budget left mutants untested),
5 a mutant survived and `--fail-on-survivors` is set.

Commands: `run` (default), `list-mutators`, `init` (writes `mutate.json`), `migrate` (converts Stryker.NET configs),
`report survivors` and `report mutant <id>` (query an existing report), and `report suggest-tests` (asks Claude for tests
that kill survivors).
Run with `--help` for every option.

### Settings files

Options can also come from `mutate.json` (editors complete it, from its [schema](schema/mutate.schema.json)), or from another file given with
`--config` (`-c`, or Stryker's `-f`/`--config-file`); the command line wins. In a repository with several languages, settings for one of
them go under `"languages"` in the same file, or in a file of their own such as `mutate.csharp.json`:

```json
{
  "thresholds": { "break": 50 },
  "languages": {
    "csharp": { "project": "src/Bank.Application/Bank.Application.csproj", "mutatorProfile": "strong" },
    "javascript": { "project": "web/payments/package.json", "testRunner": "vitest" }
  }
}
```

The same files can be written in TOON for AI agents (`mutate.toon`, `mutate.csharp.toon`). [docs/configuration.md](docs/configuration.md) says
which file wins and which files are read. Most settings at once:

```json
{
  "project": "src/Bank.Application/Bank.Application.csproj",
  "output": ".mutate",
  "mutate": ["**/*.cs", "!Statements/**"],
  "excludeMutators": ["string.*"],
  "keepEquivalent": false,
  "disableEquivalentFilters": ["equivalent.order-then-count"],
  "mutatorProfile": "default",
  "mutationLevel": null,
  "includeMutators": ["return.*"],
  "msBuildProperties": { "Configuration": "Debug" },
  "testProjects": ["tests/Bank.Application.UnitTests", "tests/**/*.IntegrationTests.csproj"],
  "concurrency": 4,
  "timeoutFactor": 1.5,
  "timeoutMs": 5000,
  "hitLimitFactor": 100,
  "loopDetection": "both",
  "guards": true,
  "testStages": 3,
  "timings": false,
  "maxMutants": 500,
  "timeBudget": "15m",
  "ignoreStatic": false,
  "confirmKills": false,
  "confirmRuns": 2,
  "audit": 5,
  "ilMutation": "off",
  "bytecodeMutation": "off",
  "reporters": ["json", "html", "markdown", "stryker"],
  "thresholds": { "high": 80, "low": 60, "break": 50 },
  "format": "text",
  "failOnSurvivors": false,
  "since": "main",
  "testFilter": "Category!=Integration",
  "runSettings": "ci.runsettings",
  "architectureTests": "FullyQualifiedName~DesignRules",
  "propertySeed": 0,
  "playwrightTimeoutMs": 5000,
  "incremental": true,
  "incrementalFile": "mutate-incremental.json",
  "testRunner": "mocha",
  "testRunnerConfig": ".mocharc.json",
  "testNodeArgs": ["--import tsx"],
  "jsEngine": "rust",
  "checker": "typescript",
  "pythonCoverage": "monitoring"
}
```

`"wasm": ["target/wasm32-wasip1/**/*.wasm"]` mutates compiled modules instead of the project's sources, and
`"native": ["target/debug/build/calculator/**/unit-*"]` compiled programs. `"llvm": "cargo test --no-run"` mutates the LLVM IR of that build.

For a solution run, `"solution": "Bank.slnx"` takes the place of `"project"`, and `"projectFilter"` (globs over the
project's path relative to the solution, or its name; `!` excludes) picks the projects to mutate.

### Output for agents and CI

`--format json` (`"format": "json"`) sends progress to stderr and prints one compact JSON object on stdout at the end:
the score and covered score, the thresholds and whether they passed, counts per outcome, the duration, the report
files, the exit code (and its name) and up to 20 survivors with file, line, mutator, original and replacement. The
`github` reporter appends a job summary (score against thresholds, outcome table, top survivors) to
`$GITHUB_STEP_SUMMARY` and, under GitHub Actions, annotates up to 50 survivors on the diff. `report survivors` and
`report mutant <id>` answer questions from an existing `.mutate/mutate-report.json` without running anything:

```powershell
dotnet mutate --format json --reporter json,github --fail-on-survivors   # stdout: {"exitCode":5,"result":"survivors","score":61.54,...}
dotnet mutate report survivors --file "Savings/**" --format json
dotnet mutate report mutant 42
```

The exit codes, the JSON fields and a workflow example are in [docs/agent-output.md](docs/agent-output.md).

### TOON and PDF reports

```powershell
dotnet mutate --reporter json,html,toon,pdf
```

`toon` writes `mutate-report.toon`: the score, the counts and every mutant in
[TOON](https://github.com/toon-format/spec), a compact text form of JSON meant for language models. Each file's mutants
are a table with the column names written once; on a report of 2,623 mutants it takes 73% fewer tokens than
`mutate-report.json`. `pdf` writes `mutate-report.pdf`, to print, archive or attach: the score
against the thresholds, every outcome, a table of files, and each undetected mutant with its line before and after.
Both work for every language. What they hold and leave out: [docs/reports.md](docs/reports.md).

### TypeScript checker

For TypeScript projects, `--ts-checker` (or `--checker typescript`, `"checker": "typescript"` in mutate.json)
type-checks every mutant with the project's own `typescript` package and its `tsconfig.json` before any test runs.
Mutants that do not compile, such as an emptied function that must return a number, are `CompileError`: they are
not tested and are left out of the score instead of counting as killed. The run prints how many were rejected, and
the check's time is the `typecheck` timing. Mutants are checked in batches in one long-lived TypeScript language
service, so the 46 mutants of `tests/fixtures/js-calculator` take 16 checks and about a second. See
[docs/typescript-checker.md](docs/typescript-checker.md).

### Dashboard

mutate.net has its own dashboard, like the Stryker Dashboard but self-hosted: a small ASP.NET Core app
(`src/Mutate.Dashboard`, one SQLite file) that keeps every uploaded report, shows it with the same HTML report view,
charts the score per branch over time and serves a README badge. Run it in the background with
`mutate-dashboard service install` (a Windows service, systemd unit or launchd daemon), or as a container from
Docker Hub, [`rafsanulhasan/mutate-dashboard`](https://hub.docker.com/r/rafsanulhasan/mutate-dashboard) (linux/amd64
and linux/arm64, non-root). Upload from a run with the
`dashboard` reporter; the project and branch come from CI variables or git when not given:

```powershell
$env:MUTATE_DASHBOARD_API_KEY = "<key>"
dotnet mutate run --reporter json,html,dashboard --dashboard-url https://mutate.example.com
```

```markdown
[![Mutation score](https://mutate.example.com/api/badges/github.com/owner/repo/main)](https://mutate.example.com/reports/github.com%2Fowner%2Frepo/main)
```

From preview 8 on you can also add a project by its folder or git address (GitHub, GitLab, Bitbucket or your own server), let the
dashboard run its mutation tests (off until you turn it on), and watch any run live with `--dashboard-live`. Set a read key
and it asks for [a sign-in](docs/dashboard.md#ask-for-a-sign-in) before it shows anything.

Hosting it, configuration, API keys and the API are in [docs/dashboard.md](docs/dashboard.md).

### Coming from Stryker.NET

The full guide, with every setting and mutator name, is [docs/migrating-from-stryker.md](docs/migrating-from-stryker.md).

`dotnet mutate` reads a `stryker-config.json` when there is no `mutate.json`, and it can be started from the test
project's folder as `dotnet stryker` is: it then mutates the project that test project references. `--config` also
takes a Stryker config, recognized by its `"stryker-config"` object, so focused configs keep working as they are:

```powershell
dotnet mutate -c stryker-config.payments.json
```

To convert them for good, `migrate` writes a `mutate.json` per Stryker file and prints a note for each setting that
was changed or dropped (the settings of Stryker's dashboard are dropped because mutate.net has [its own](#dashboard)):

```powershell
dotnet mutate migrate                                    # stryker-config.json -> mutate.json, same folder
dotnet mutate migrate --source stryker-config.payments.json --target ../mutate/payments.json
dotnet mutate migrate --source "stryker-config.*.json" --target ../mutate   # mutate.payments.json, mutate.lending.json, ...
```

A Stryker config's paths (`project`, `test-projects`, `solution`) are read the way Stryker.NET reads them: from
the folder you run in, not the config file's folder, so `dotnet mutate -f build/stryker/stryker-config.json` from the
repository root works when `dotnet stryker -f build/stryker/stryker-config.json` does. `project` is a name that is
searched for, as in Stryker. A `mutate.json` keeps its own rule: paths relative to the file.

Paths in the written files are rewritten for the target's folder. `migrate` assumes Stryker ran in the config's
folder; if it ran elsewhere, pass that folder with `--base-path`:

```powershell
dotnet mutate migrate --source build/stryker/stryker-config.json --base-path .
```

Stryker mutator names in `ignore-mutations` (`String`, `Arithmetic operators`, `linq.FirstOrDefault`, ...) become
`excludeMutators` ids.

If a run seems slow to start, `--verbose` (`-v`) stamps every line with the time since start and shows each step:
tool start-up, the config and projects it picked, the `dotnet build` command and its output, and the load phases.
Without it, a step still prints "still building ..." every 10 seconds and how long it took when that was over 2 s.

Leave out a mutant that is not worth a test with a comment, in every language, and say why. This is from the [Bank](samples/Bank)'s `Money`:

```csharp
public Money Abs() => Amount < 0m ? Negate() : this; // mutate-disable-line rel.lt-to-le -- the negative of 0 is 0
```

There are also blocks of lines, the attribute `[ExcludeFromMutationCoverage]` for C# and F#, levels in `.editorconfig` and `--ignore-method`. In `.editorconfig`,
`mutate_mutator.arith.severity = error` makes the run fail when such a mutant survives. Code marked `[ExcludeFromCodeCoverage]` is still mutated.
[docs/leaving-mutants-out.md](docs/leaving-mutants-out.md) has all of it, and says which one wins.

## How it works

1. **Load.** The first run uses MSBuildWorkspace, which runs a design-time build and returns the real
   compiler inputs (references, defines, analyzers, source-generator output). Those inputs are cached in
   `obj/mutate/`, so later runs rebuild the compilation directly and skip MSBuild (1.9 s down to 65 ms on
   the sample) until the project's build inputs or file list change. See [docs/performance.md](docs/performance.md).
2. **Generate.** Each file is walked once, in parallel. Mutators are looked up by syntax kind, so a node costs
   one table lookup. Every candidate is type-checked by speculative binding before it is kept, and code
   that must stay constant (attributes, `const`, case labels, patterns, default values) is skipped up front.
3. **Place (schemata).** Each mutated expression becomes
   `(MutantControl.Is(17) ? (a - b) : MutantControl.Is(18) ? (...) : (a + b))`; statements become
   `if/else` chains. Sites nest, so one compile holds every mutant.
4. **Emit, rolling back only what fails.** The mutated compilation is emitted once. If that fails, each
   compile error is traced to the mutant whose branch or site contains it (or, failing that, the enclosing
   member); only those mutants are dropped and marked `CompileError`, and the emit is retried. A small runtime class
   (`MutateNet.Runtime.MutantControl`) is compiled in from source, so the project needs no new package.
   It reads the active mutant from a small memory-mapped control file (`MUTATE_CONTROL_FILE`) and can record
   which mutants a test reaches.
5. **Cover.** The test project is built and its output put in a sandbox with the mutated assembly in its place
   (assemblies are hard-linked, not copied, so the sandbox costs next to no disk; it lies beside the original, as `bin/mutate-<id>/<framework>`, so that paths
   such as `../../../TestFiles` still work, and is deleted after the run), and
   started in MTP server mode, or in VSTest's `testhost` kept open between runs. The tests (those `--test-filter` selects) run once with no mutant active, and the
   control file records which mutants each reached: each test on its own in a suite of up to 256 tests, in batches
   of neighbouring tests in a larger one, spread over the hosts. A failing test here stops the run.
6. **Test.** Mutants no test reaches are `NoCoverage`. For the rest, a pool of warm hosts runs only the
   covering tests, fastest first, and stops at the first failure. Switching mutants is a write to the control
   file, so hosts never restart. A mutant that runs past its time limit (baseline × 1.5 + 5 s) is a `Timeout`
   and its host is replaced. Most such mutants are endless loops, and those stop much sooner: the coverage
   pass counts how often each mutant's switch is reached, and once the active mutant's code runs more than
   that count × `hitLimitFactor` (default 100, at least 1000) times, the switch throws and the mutant is a
   `HitLimit` at once, in a host that stays warm. Every mutant that a limit stopped is tested once more with higher limits, and counts as killed only when it is
   stopped again. This is the default in every language: C#, F#,
   JavaScript and Python stop the loop in the warm host, and Rust and Go, which run a process per mutant, end that
   process at once (Python's `monitoring` coverage takes the counts from the workers' timing run). With a plain test
   command (`--test-runner command`) the command's own processes count and stop. The time limit stays for what no
   count can see: a deadlock, or an await that never completes.
   `--loop-detection` picks one of the two; see [docs/loop-detection.md](docs/loop-detection.md). Mutants in code that runs once per process (static constructors, static field
   and property initializers) run every test in a fresh host that has the mutant active from the start (`--ignore-static` skips the static ones). For C# the
   coverage pass runs each test twice in the same host to find more such code (caches, lazily loaded tables) and
   tests that pass only once per process; their mutants run in a fresh host too. The killing
   tests of a warm host run there again with no mutant active, 25 kills at a time; if one fails, an earlier mutant
   broke the host, so it is replaced and the mutants judged there are tested again.

Every mutant gets a **stable key**: a hash of the file, the enclosing type and member, the member's tokens
(not its formatting), the mutator and the mutant's token position. Reformatting or editing another member
leaves the key unchanged, which is what the result cache in milestone 3 builds on.

## Mutators

By language, with the changes every language has first. This is an overview: [docs/mutators.md](docs/mutators.md) lists
every mutator by id, and `dotnet mutate list-mutators --language <name>` prints them.

| Language | Mutators | Of them |
| --- | ---: | --- |
| C# | 449 | 298 by default, 44 opt-in, 37 for IL (`--il`), 17 for Blazor, 14 for Razor Pages and MVC views, 17 for FsCheck and CsCheck tests, 13 for architecture tests, 9 for Playwright tests |
| F# | 284 | 243 by default, 41 opt-in |
| JavaScript and TypeScript | 130 | |
| Rust | 72 | |
| Go | 78 | |
| Python | 123 | |
| Java | 127 | experimental: 99 in source, 28 for compiled classes (`--bytecode`) |
| C and C++ | 51 | experimental |
| PHP | 148 | experimental |
| Assembly | 26 | experimental |
| WebAssembly | 26 | experimental, for compiled modules (`--wasm`) |
| Machine code | 26 | experimental, for compiled programs (`--native`) |
| LLVM IR | 26 | experimental, for clang and cargo builds (`--llvm`) |

### Common Mutators

These 22 are in every source language but assembly, each in the language's own syntax, and are counted in the table above:

| Kind | Changes |
| --- | --- |
| Arithmetic | `+` ↔ `-`, `*` ↔ `/`, `%` → `*` (`/` in Rust and Python) |
| Relational | `<` → `<=`, `<=` → `<` and `>`, `>` → `>=`, `>=` → `>` and `<` |
| Equality | `==` ↔ `!=` |
| Logical | `&&` ↔ `\|\|`, `!x` → `x` |
| Bitwise | `&` ↔ `\|`, `^` → `&`, `<<` ↔ `>>` |
| Unary | `-x` → `x` (`+x` in Python) |

`true` ↔ `false` is in every language but Go, and `+=` ↔ `-=` in every language but F#, which has no such operator.
The sections below list what each language has on top.

### C#

The C# set covers what Stryker.NET mutates, and more:

| Group | Examples |
| --- | --- |
| Relational, logical and bitwise | `<` → `>=`, `>` → `<=`, `^` → `==` on booleans, `<<` and `>>` ↔ `>>>` |
| Conditions | the condition of `if`, `while`, `do`, `for` and `?:` → `true`, `false`, `!(condition)` |
| Unary | `++` ↔ `--` (also in `for` incrementors), `+x` → `-x`, `~x` → `x`, `checked(x)` → `x` |
| Assignment | `+=` ↔ `-=`, `*=` ↔ `/=`, `??=` → `=` |
| Null | `a ?? b` → `a`, `b` or `b ?? a` |
| Patterns | `x is P` ↔ `x is not P`, `and` ↔ `or` |
| Boolean | `true` ↔ `false` |
| String | `"text"` → `""`, `""` → `"mutate.net"`, `$"..."` → `""`, `string.Empty` → `"mutate.net"`, `StartsWith` ↔ `EndsWith`, `ToUpper` ↔ `ToLower`, `PadLeft` ↔ `PadRight`, ... |
| Math | `Floor` ↔ `Ceiling`, `Min` ↔ `Max`, `Sin` ↔ `Cos`, `Exp` ↔ `Log`, ... |
| LINQ | `First` ↔ `Last`, `First` → `FirstOrDefault`, `Any` ↔ `All`, `OrderBy` ↔ `OrderByDescending`, `Skip` ↔ `Take`, `Sum` → `Max`, remove `Distinct()`, ... |
| Initializers | `new T { A = 1 }` → `new T { }`, `new List<int> { 1, 2 }` → `new List<int> { }`, `[1, 2]` → `[]`, `[]` → `[default]` |
| Statements | remove a call, assignment, increment or await; remove `return;`, `throw`, `break`, `continue`; `break` ↔ `continue` |
| Blocks | empty a method, accessor or local function body (`return default` when it returns a value), and the body of an `if`, `else`, loop or `try` |
| Async | `x.ConfigureAwait(false)` → resume on the caller's context, `x.ConfigureAwait(true)` → resume off it, both made testable (below); [how to kill them](docs/configure-await.md) |
| Parallel tasks | `Task.WhenAll` ↔ `Task.WhenAny`; `Parallel.ForEach` and `Parallel.ForEachAsync` over the first item only, with their exceptions lost (`ForEachAsync`), or one item at a time (strong profile); [how to kill them](docs/parallel-tasks.md) |
| Architecture | for architecture tests only: a layer uses the one above it, `sealed class` → `class`, `internal` → `public`, `AccountService` → `Account`, a type in another namespace ([more](docs/architecture-tests.md)) |
| Blazor | remove `@onclick="Save"`, a component parameter or `@expression`; `@bind` → one-way; `Changed.InvokeAsync(x)` → `Task.CompletedTask`; `ShouldRender` → `true`, `false` ([all of them](docs/blazor.md#the-mutators)) |
| Razor Pages, MVC views | remove `@expression`, `<partial>` or `asp-route-id="@Model.Id"`; `<form asp-page="Edit">` → `<form>`; `RedirectToPage("Index")` → `Page()`; `NotFound()` → `Page()` ([all of them](docs/razor-pages.md#the-mutators)) |
| Stores | for Fluxor: a reducer returns the old state or drops one member, an action is not dispatched, an effect does nothing, `MayDispatchAction` → `true`, `false` ([all of them](docs/stores.md#c-fluxor)) |
| Streams | for Rx.NET and R3: `CombineLatest` ↔ `Zip`, `Switch()` → `Merge()`, `Throttle(t)` → `Sample(t)`, remove `Catch(f)`, `Retry(n)` or `DistinctUntilChanged()`, a subscriber without `onError` ([all of them](docs/reactive.md#c-and-f)) |
| ReactiveUI | `RaiseAndSetIfChanged(ref f, v)` → `f = v`, `WhenAnyValue(...)` without its first value or its later ones, a command without `canExecute`, `Bind` → `OneWayBind` ([all of them](docs/reactive.md#reactiveui-c)) |
| Playwright | for apps with Playwright tests: hide an element, disable a button, `<button>` → `<span>`, break a link, status 500 for a page that works, 200 for an error; for page objects: `Expect(x).ToBeVisibleAsync()` ↔ `Expect(x).Not.ToBeVisibleAsync()`, `First` ↔ `Last` ([all of them](docs/playwright.md#mutators)) |

A mutant that stops the code compiling (a variable read before it is assigned, say) is found by compiling it on
its own, and only that mutant is dropped.

#### Stronger mutator profile (C# and F#)

More mutators find more weak tests, at the cost of more mutants to run and more equivalent ones. They are opt-in:
`--mutator-profile strong` (`"mutatorProfile": "strong"`) adds the full relational matrix (`<` → `>`, `==`, `!=`,
...), switch arm and section removal, `x with { ... }` → `x`, date/time sign flips (`AddDays(n)` → `AddDays(-n)`),
`StringComparison` and culture swaps, dropping optional and format-provider arguments, type-driven return values
(`""`, empty collections, `default`), `throw new XException(...)` → `throw new Exception(...)`, and `0` ↔ `1`/`n` → `0`
constants, and seven more `arch.*` mutators for architecture tests; `all` also adds `n` → `n + 1` and `n` → `-n`.
To pick single ids or groups instead,
`--include-mutator return.*` (`"includeMutators"`); `--exclude-mutator` still wins. Stryker.NET's levels work
too: `--mutation-level Basic|Standard|Advanced|Complete` (`"mutationLevel"`) picks mutators by level instead of a
profile, and a Stryker config's `mutation-level` is kept. `list-mutators` shows each id's
profile (`--mutator-profile strong` lists only what that profile runs). See [docs/mutator-profiles.md](docs/mutator-profiles.md).

#### FsCheck and CsCheck tests (C#)

Property-based tests generate random inputs, so a mutant that only some inputs reveal would be killed in one run and
survive the next. mutate.net gives FsCheck and CsCheck tests, those of F# projects too, the same inputs in every run (`--property-seed <n>`,
`"propertySeed"`, default 0; `random` leaves them random), and turns on mutators made for the kinds of tests it finds:

| Kind of test | Mutators |
| --- | --- |
| Any FsCheck or CsCheck test | swap two arguments, `a - b` → `b - a`, `a.CompareTo(b)` → `b.CompareTo(a)` |
| Model-based | add or remove at the other end of a list, lose the second write to a dictionary key |
| Metamorphic | swap two neighbouring statements that use the same state |
| Specification, state machine | `State.Sent` → `State.Settled` |
| Parallel | remove a `lock`, `Interlocked.Increment(ref x)` → a plain read and write, `ConcurrentDictionary.AddOrUpdate` → a lookup, then a write |
| Equality | `GetHashCode` by identity, `Equals` by reference, `Equals` without one of its members |
| Regression (`Check.Hash`) | no rounding, the other midpoint rounding, `float` precision |
| Performance (`Faster`) | a method with a loop takes ten times as long |

`--exclude-mutator property.*` turns them off. See [docs/property-testing.md](docs/property-testing.md).

#### Playwright tests (C#)

When a test project uses Playwright for .NET, nine mutators turn on that only a browser or an HTTP client notices: an
element that is there but not visible, a disabled button, a heading that is no heading to a screen reader, a link that
leads nowhere, an error page that answers 200. Playwright waits 30 s for a button that a mutant took away; mutate.net makes that 5 s in its
sandbox (`--playwright-timeout-ms`, `"playwrightTimeoutMs"`). The app has to run in the test process, which
`WebApplicationFactory.UseKestrel` does. `--exclude-mutator playwright.*` turns the mutators off. See
[docs/playwright.md](docs/playwright.md).

#### IL mutation: generated code

Code with no hand-written source, such as source-generator output (System.Text.Json contexts, `[GeneratedRegex]`,
`[LoggerMessage]`, MVVM toolkit properties, your own generators), is not mutated in source. `--il generated`
(`"ilMutation": "generated"`) also mutates it in IL: after the mutated assembly is built, the methods whose sequence
points lie in generated files (generator output, `.g.cs`, `.designer.cs`, files marked `<auto-generated>`) are rewritten
with Mono.Cecil. Each changed instruction becomes a schema too, `MutantControl.Is(id) ? mutated : original`, so the IL
mutants sit in the same assembly as the source mutants and use the same switch: coverage, the hit limit, warm hosts and
the result cache work as for source mutants. Instructions under hidden sequence points (state machine dispatch, closure
set-up and other compiler plumbing) are left alone. Each mutant is mapped to its file and line through the PDB;
generator output is reported as `generated/<generator assembly>/<generator>/<file>`, and the HTML and Stryker reports
show its source, read from the compilation. IL mutants are marked `"origin": "il"` in `mutate-report.json`.
`--il all` mutates every method in IL instead of in source. The default is `off`: generated code is usually not what
a project tests (System.Text.Json contexts alone gave Mutate.Core 2,344 mutants that mostly survive), so it is opt-in,
and `--mutate '!generated/System.Text.Json.SourceGeneration/**'` or `--exclude-mutator il.*` narrows it.

| Group (`il.*`) | Examples |
| --- | --- |
| Arithmetic | `add` ↔ `sub`, `mul` ↔ `div`, `rem` → `mul` (also the `.ovf` and `.un` forms); not in methods that use pointers |
| Comparisons | `ceq`, `cgt`, `clt` and their negations as the C# operators: `<` → `<=` and `>=`, `==` ↔ `!=`, `!= null` → `== null` |
| Branches | `blt` → `ble` and `bge`, `beq` ↔ `bne.un`, ... (signed and unsigned), `brtrue` ↔ `brfalse` |
| Bitwise | `and` ↔ `or`, `xor` → `and`, `shl` ↔ `shr` |
| Constants | `true` ↔ `false` (where stored, passed or returned as a bool), numbers `n` → `n + 1`, `"text"` → `""`, `""` → `"mutate.net"` |

A strong-named assembly is rewritten without re-signing (a warning says so): .NET and full-trust .NET Framework do not
check the signature.

#### ConfigureAwait

**[How to kill ConfigureAwait mutants](docs/configure-await.md)** has xUnit tests that do it, and the evidence that they work.

They use `CountingContext` from the small package [`MutateNet.Testing`](https://www.nuget.org/packages/MutateNet.Testing).

`ConfigureAwait(false)` → `true` is a mutant Stryker.NET makes that ordinary tests don't notice: resuming on the
caller's context only matters when a SynchronizationContext is present, and only when the task is still running
at the await. mutate.net's `async.configure-await-capture` mutant settles that race: with a context captured, the task's
result or exception and the code after the await go through the context every time. A test that checks that nothing is
sent to its context kills it on every run; a test that only awaits the call does not (up to preview7 it did). It is on
by default; turn it off with `--exclude-mutator async.configure-await-capture` or
`"excludeMutators": ["async.configure-await-capture"]`.

`ConfigureAwait(true)` → `false` has the same problem the other way round: it only shows when the await captures a
context (a SynchronizationContext or a non-default TaskScheduler), and then only when the task is still running,
since a task that is already done continues inline, still on the context. mutate.net's `async.configure-await-release`
mutant settles that race. With a context captured, the task's outcome is passed on through the context, after the
code holding it has suspended at the await, and the code after the await then runs on the thread pool, never inline
on the context, with the task's result or exception. A test that checks the code resumes on its context (a UI
thread, a single-threaded test context, an exclusive scheduler) kills it on every run. Without a context there is
nothing to leave and the mutant awaits as the original does: an equivalent mutant that survives on every run instead
of flaking. A caller that blocks the context's only thread on that await waits forever, as it would with the original
while the task runs (the runner's timeout catches it). No `true` ↔ `false` mutant is made for either flag.

#### Equivalent mutants

Some mutants cannot change what the code does, so no test can kill them: `x * 1` → `x / 1`, `b < 300` → `b <= 300` on
a `byte`, `new[] { x }.First()` → `.Last()`, `-0` → `0`, a `continue;` at the end of the loop body's last `if` branch.
C# runs filters that prove such mutants equivalent, each with an id (`equivalent.*`, listed by `list-mutators`); a
proven mutant is not placed or tested and does not count in the score. The console summary says "N equivalent mutants
filtered", `mutate-report.json` has `equivalentFiltered` and lists them per project under `equivalentMutants`, and
`--verbose` prints each one. The filters only drop a mutant when the original and the mutant compute the same value,
with the same side effects and exceptions, for every input (decimal, floating-point `-0.0` and user-defined operators
are left alone). `--keep-equivalent` (`"keepEquivalent": true`) turns them off, `--disable-equivalent-filter <id>`
(`"disableEquivalentFilters"`) one of them. Real code rarely holds such mutants: none of the 9,203 mutants of
mutate.net's own Core, CSharp and Cli projects and the Calculator sample is filtered. See
[docs/equivalent-mutants.md](docs/equivalent-mutants.md).

### F#

The F# set (`dotnet mutate list-mutators --language fsharp`) has every C# mutator whose syntax exists in F#, under
the same id, except for numbers (`number.*`) and list and array literals (`collection.*`): 284 mutators, 223 in preview7
and 30 before. They are found with FSharp.Compiler.Service's syntax tree and types and placed as `if MutantControl.Is n then mutated else original`, on one line or as a block.
See [docs/fsharp.md](docs/fsharp.md) for what is left alone and the known gaps.

| Group | Examples |
| --- | --- |
| Operators and conditions | `<` → `>=`, `>` → `<=`, `+x` → `-x`, `~~~x` → `x`; an `if`, `elif` or `while` condition → `true`, `false` or negated |
| Statements and blocks | removes `x <- y`, calls that return unit, `do!`, `yield`, `raise` and `failwith`, and whole bodies |
| Collections and LINQ | `List.head` ↔ `List.last`, `Seq.exists` ↔ `Seq.forall`, `Array.sortBy` ↔ `Array.sortByDescending`, `List.sum` → `List.max`, `xs.First()` ↔ `xs.Last()`, `[ a; b ]` → `[]`, `[]` → a list with one default element |
| Literals, strings, math, regex | `true` ↔ `false`, `"text"` → `""`, `""` → `"mutate.net"`, numbers → `0`, `0` → `1`, `ToUpper` ↔ `ToLower`, `floor` ↔ `ceil`, `Regex` patterns |
| Options and async | `defaultArg a b` → `a` or `b`; `ConfigureAwait(false)` and `(true)`; `Task.WhenAll` ↔ `Task.WhenAny`, `Parallel.ForEach` over the first item only ([how to kill them](docs/parallel-tasks.md)) |
| Stores | Fluxor and Elmish: `{ model with A = 1 }, Cmd.ofMsg m` → `model, Cmd.ofMsg m` and `{ model with A = 1 }, Cmd.none` ([all of them](docs/stores.md#f-fluxor-and-elmish)) |
| Streams | System.Reactive and FSharp.Control.Reactive: `Observable.merge a b` → `Observable.concat a b`, remove `Observable.distinctUntilChanged` ([all of them](docs/reactive.md#c-and-f)) |
| `strong` profile | match arms removed, `{ x with A = 1 }` → `x`, returned values → a default, dates, cultures, optional arguments, exception types |

### JavaScript and TypeScript

The JavaScript/TypeScript set (`dotnet mutate list-mutators --language javascript`) covers most of what StrykerJS mutates.
Not covered yet are `>>>`, assignments such as `&=` and `<<=`, `charAt`, `Date` setters and emptied `case` clauses.
The Babel and the Rust engine find the same mutants:

| Group | Examples |
| --- | --- |
| Operators | `<` → `>=`, `>` → `<=`, `===` ↔ `!==`, assignment swaps as in C#, and `??` → `&&` |
| Conditions | the condition of `if`, `while`, `do`, `for` and `?:`, and any comparison or `&&`/`\|\|` → `true`, `false` |
| Unary | `++` ↔ `--`, `+x` → `-x`, `~x` → `x` |
| Literals | `true` ↔ `false`, `"text"` → `""`, `""` → `"mutate.net"`, `` `text` `` → ``` `` ```, `[a]` → `[]`, `[]` → `["mutate.net"]`, `{ a: 1 }` → `{}` |
| Calls | `some` ↔ `every`, `startsWith` ↔ `endsWith`, `min` ↔ `max`, ...; `xs.filter(f)`, `xs.sort()`, `s.trim()`, `xs.slice(1)` → the receiver; `a?.b` → `a.b` |
| Functions | `() => x` → `() => undefined` |
| Stores | Redux, Redux Toolkit, `useReducer`, NgRx and redux-saga: `{ ...state, a: 1 }` → `state`, `{ a: 1 }` or a change of the old state; remove a case, a slice or an effect; a selector without memoization ([all of them](docs/stores.md#javascript-and-typescript)) |
| Streams | RxJS: `switchMap(f)` → `mergeMap(f)`, `debounceTime(t)` → `throttleTime(t)`, remove `catchError(f)`, `takeUntil(x)` or `takeUntilDestroyed()`, a subscriber without `error` ([all of them](docs/reactive.md#javascript-and-typescript)) |
| Statements and blocks | remove a call, assignment, increment, `return;`, `throw`, `break` or `continue`; empty a function, `if`, `else`, loop or `try` body |
| Regex | in `/ab+c/g` literals and string patterns of `new RegExp("...")` / `RegExp("...")`, the 14 `regex.*` mutators of the C# set: remove an anchor (`^`, `$`, `\b`), remove a quantifier or make it lazy or change its bounds (`a+` → `a`, `a+?`, `a{2,}`), negate a class, remove a member or widen it (`[a-z]` → `[^a-z]`, `[b-z]`, `[\w\W]`), `\d` ↔ `\D`, `\d` → `d` or `[\d\D]`, `\p{L}` ↔ `\P{L}`, `(a)` → `(?:a)`, `(?=a)` ↔ `(?!a)`; flags stay, and a result that is not a valid regex is dropped |

### Rust

The Rust set (`dotnet mutate list-mutators --language rust`) covers most of what cargo-mutants mutates, plus `<=` → `<`, `>=` → `>`,
`true` ↔ `false`, stores and streams. cargo-mutants also changes `const fn`, functions that return a generic type, a mutable
reference or an `impl Iterator`, and struct fields next to `..Default::default()`, and it has more values for tuples, arrays and maps:

| Group | Examples |
| --- | --- |
| Function bodies | replaced by a value of the return type: `0`, `1`, `-1`, `true`, `false`, `String::new()`, `"xyzzy".into()`, `None`, `Some(..)`, `vec![]`, `Ok(..)`, `Default::default()`, `()` |
| Operators | `+` → `*`; `-` → `/`; `*` → `+`; `/` → `%`; `%` → `+`; `<` → `>`, `==`; `>` → `<`, `==`; the same and the common changes for `+=` and the other compound assignments |
| Boolean | `true` ↔ `false` |
| Match | remove an arm when a `_` arm follows; a guard → `true`, `false` |
| Stores | a Yew or Yewdux reducer returns the state it was given ([more](docs/stores.md#rust-yew-and-yewdux)) |
| Streams | rxrust, futures and tokio-stream: `take(n)` → `take(usize::MAX)`, `filter(p)` lets everything through ([more](docs/reactive.md#rust)) |

Tests, `#[cfg(test)]` code, `const` and `static` items, `const fn`, macro bodies and `#[mutants::skip]` items are left alone.
Doc tests are not run, so code that only they reach counts as not covered. `#![no_std]` crates are not supported yet.
A mutant that does not compile (a `-` on a `String`, a `Default::default()` for a type without `Default`) is found
from the compiler's error spans, left out as a compile error, and the build runs again.

### Go

The Go set (`dotnet mutate list-mutators --language go`) covers what Gremlins mutates, but for its opt-in `continue` → `break`, checked against the types
from go/types so that nearly every mutant compiles (`+` → `-` is not tried on strings). The few that do not are left out as compile errors:

| Group | Examples |
| --- | --- |
| Relational and bitwise | `<` → `>=`, `>` → `<=`, `&^` → `&` |
| Statements | `x++` ↔ `x--`, `+=` ↔ `-=` and the other compound assignments, `x += y` → `x = y`, `break` → `continue` in a loop |
| Bubble Tea | a message is ignored, a returned `tea.Cmd` → `nil` ([more](docs/stores.md#go-bubble-tea)) |
| Streams | RxGo and samber/ro: `Merge(a, b)` ↔ `Concat(a, b)`, `Take(n)` ↔ `Skip(n)`, remove `Filter(p)` or `Retry(n)` ([more](docs/reactive.md#go)) |

Tests, generated files and `const` declarations are left alone. Packages that use cgo are not supported yet: the run stops, unless
`--mutate` leaves their files out. A `go.work` file is ignored.

### Python

The Python set (`dotnet mutate list-mutators --language python`) covers every kind of mutant mutmut makes, plus the
boundary negations and `break` → `continue`:

| Group | Examples |
| --- | --- |
| Arithmetic | `//` → `/`, `**` → `*` |
| Comparison | `<` → `>=`, `>` → `<=`, `is` ↔ `is not`, `in` ↔ `not in` |
| Unary and conditional | `~x` → `x`, `+x` → `-x`, a conditional expression forced down each branch |
| Literals | numbers + 1, strings to `"XX…XX"`, lower and upper case, `True` ↔ `False`, also in `case` patterns |
| Calls | each argument to `None` and removed, `dict(a=…)` keywords renamed, `.lower()` ↔ `.upper()` and the other mirrored string methods, `deepcopy` → `copy` |
| Statements | `a = b` → `a = None`, `+=` ↔ `-=` and the other augmented assignments, `a += b` → `a = b`, `break` → `return` and `continue`, `continue` → `break`, a `case` removed, `lambda: x` → `lambda: None` |
| Streams | RxPY: `flat_map_latest(f)` → `flat_map(f)`, `debounce(t)` → `throttle_first(t)`, remove `catch(f)` or `retry(n)` ([more](docs/reactive.md#python)) |

### Java, C, C++ and PHP

Experimental. The four share one engine and one core set (`dotnet mutate list-mutators --language java`, `cpp` or `php`):

| Group | Examples |
| --- | --- |
| Relational and conditions | `<` → `>=`, `>` → `<=`; a condition without an operator of its own is negated |
| Assignment and update | `+=` ↔ `-=` and the other compound assignments, `x += y` → `x = y`, `x++` ↔ `x--` |
| Return values | `0`, `true`, `false`, `null`, an empty string or collection, by the declared type |
| Statements | remove a call; `break` ↔ `continue` in a loop |
| Literals and calls | `true` ↔ `false`, `max` ↔ `min` |
| Java | `>>>` → `<<`; `BigDecimal` and `BigInteger`: `a.add(b)` ↔ `a.subtract(b)`, `a.multiply(b)` ↔ `a.divide(b)` |
| Streams (Java, PHP) | RxJava, Reactor and RxPHP: `switchMap(f)` → `flatMap(f)`, `merge` ↔ `concat`, remove `onErrorReturn(f)` or `retry(n)` ([more](docs/reactive.md#java)) |
| PHP | `===` ↔ `!==`, `a ?? b` → `a` or `b`, `a . b` → `a` or `b`, `(int) x` → `x`, `trim(x)` → `x`, `foreach` over nothing, `n` → `n + 1`, `**` → `*`, remove a `throw`, `&&` ↔ `\|\|`, less visible methods, arms of a `match`, `catch` and `finally`, regular expressions, default values ([more](docs/php.md#mutators)) |

For Java, `--bytecode generated` (`"bytecodeMutation": "generated"`) also mutates what is not in `.java` files, in the compiled classes: the code of
Lombok, MapStruct and other annotation processors, and Kotlin, Scala and Groovy. `--bytecode all` mutates every class there instead of in source. It is
`off` by default. See [docs/java.md](docs/java.md#mutating-the-compiled-classes).

### Assembly

Experimental. 26 mutators for x64 (GNU assembler and NASM) and Arm64 (GNU assembler), such as `add` ↔ `sub`, `jl` → `jge` and `jle`,
`shl` ↔ `shr`, a number + 1, and a store or a call removed. See [docs/assembly.md](docs/assembly.md#mutators).

## Repository layout

| Path | What it is |
| --- | --- |
| `src/Mutate.Core` | Language-neutral core: mutants, stable keys, outcomes, scores, the report model, `ILanguageModule`, `ITestRunner`, the scheduler |
| `src/Mutate.Runtime` | The runtime switch compiled into every mutated assembly (kept C# 7.3 / netstandard2.0 compatible) |
| `src/Mutate.CSharp` | C# language module: mutators, placement guards, schemata, rollback, project loading, IL mutation of the emitted assembly and architecture mutants (Mono.Cecil) |
| `src/Mutate.Mtp` | Test runner for Microsoft.Testing.Platform and VSTest projects: sandbox, warm test hosts, control file, and the separate runner for architecture tests |
| `src/Mutate.JavaScript` | JavaScript/TypeScript language module and test runners (Vitest, Jest, Mocha, Jasmine, Karma, Cucumber, Tap, command); drives the `mutate-js` engine |
| `js/` | `mutate-js`, the Node.js engine: warm drivers for the test runners, and the Babel mutators and schemata (the fallback) |
| `rust/mutate-js-core` | The JavaScript/TypeScript engine in Rust (oxc), the default; built with the .NET solution when cargo is installed and shipped as `js/native/<rid>/` |
| `src/Mutate.Testing` | The package `MutateNet.Testing` for test projects: `CountingContext`, to test `ConfigureAwait` |
| `src/Mutate.Rust` | Rust language module and test runner: copies the package, builds the tests with cargo and runs the test binaries |
| `rust/mutate-rust-core` | The Rust engine (syn): finds the mutants of a Cargo package and writes them into its sources; shipped as `rust/native/<rid>/` |
| `src/Mutate.Go` | Go language module and test runner: copies the module, builds each package's test binary with `go test -c` and runs them |
| `go/mutate-go-core` | The Go engine (go/types, standard library only): finds the mutants of a Go module and writes them into its sources; shipped as `go/native/<rid>/` |
| `src/Mutate.Python` | Python language module and test runner: copies the project, compiles the instrumented files and runs pytest workers with mutate.net's plugin |
| `rust/mutate-py-core` | The Python engine (tree-sitter): finds the mutants of a Python project and writes them into its sources; shipped as `python/native/<rid>/` |
| `src/Mutate.Tree` | What Java, C, C++ and PHP share: the client of their engine, mutant placement and compile errors |
| `src/Mutate.Java` | Java language module and test runner: builds with Maven or Gradle, compiles the mutants with javac and runs the tests in warm JVMs on the JUnit Platform |
| `src/Mutate.Cpp` | C and C++ language module and test runner: builds a mutated copy with CMake and runs the test programs CTest lists |
| `src/Mutate.Assembly` | Finds the mutants of GNU assembler and NASM files and writes them into the copy; used by `src/Mutate.Cpp` |
| `src/Mutate.Php` | PHP language module and test runner: mutates a copy and runs PHPUnit in one process that forks for each mutant |
| `rust/mutate-tree-core` | The engine for Java, C, C++ and PHP (tree-sitter); shipped as `tree/native/<rid>/` |
| `src/Mutate.Compiled` | Module and test runner for compiled code, for `--wasm`, `--native` and `--llvm` |
| `rust/mutate-wasm-core` | The WebAssembly engine: finds mutants through the debug information, writes them into the module and runs its tests in wasmtime; shipped as `wasm/native/<rid>/` |
| `rust/mutate-native-core` | The machine code engine: finds mutants through the debug information and runs the tests with the instructions changed in memory; shipped as `native/native/<rid>/` |
| `rust/mutate-llvm-core` | The LLVM IR engine: stands in for clang and rustc during the project's build, puts the mutants into the IR and runs the tests; shipped as `llvm/native/<rid>/` |
| `rust/mutate-debug-core` | What both engines share: reads the debug information and the operators of the source |
| `src/Mutate.FSharp` | F# language module: reads the project's fsc command line from MSBuild, finds mutants with FSharp.Compiler.Service, places schemata and compiles them with fsc; tests run on `Mutate.Mtp` |
| `src/Mutate.Cli` | Commands and config shared by both front ends |
| `src/Mutate.Tool` | `dotnet mutate`, a .NET tool for net10.0 and net11.0 |
| `src/Mutate.App` | `mutate`, a self-contained single-file ReadyToRun binary |
| `src/Mutate.Dashboard` | The self-hosted dashboard: report uploads, history, badges and pages (ASP.NET Core, SQLite); not part of the tool package |
| `src/Mutate.Dashboard.Client` | The dashboard's pages: Blazor components that run on the server or, once downloaded, in the browser |
| `tests/Mutate.Dashboard.BrowserTests` | The dashboard in Chromium, with Playwright. The first run downloads the browser (about 150 MB), unless `MUTATE_BROWSER` names one |
| `src/Mutate.Site`, `site/` | The website, built from the Markdown files of this repository ([docs/publishing-site.md](docs/publishing-site.md)) |
| `tests/` | xUnit v3 tests on Microsoft.Testing.Platform, and `tests/fixtures`: small projects, one per test framework or runner, that the end-to-end tests mutate |
| `samples/` | Two applications to try and to benchmark: `Bank` (large) and `Calculator` (small), each in C#, F#, Rust, Go, Python, Java, C, C++ and PHP, and in TypeScript ([samples/README.md](samples/README.md)) |
| `build/` | `pack.sh` (the .NET tool and the engines for every platform), `dashboard.sh` (the dashboard on its own) and [`installers/`](build/installers), everything that creates the installers: Windows .exe and .msi, .deb, macOS .pkg, install scripts, and the Homebrew, npm and winget packages |
| `docs/spikes/` | Milestone 0 spike notes |

## Building the two front ends

```powershell
dotnet pack src/Mutate.Tool -c Release -o artifacts/pkg
dotnet publish src/Mutate.App -r win-x64 -c Release -o artifacts/mutate
```

IL mutation uses Mono.Cecil in `Mutate.CSharp` only (plain managed code, fine in the single-file app); `Mutate.Core`
stays AOT-compatible. Native AOT was tried for the standalone CLI and does not work yet, because Roslyn's workspace services are
composed through MEF. See [docs/spikes/m0-native-aot.md](docs/spikes/m0-native-aot.md).

## Benchmarks

### The two samples in every language

The [Calculator and the Bank](samples/README.md), each with its unit and integration tests, with the final preview9 code on one 4 vCPU Linux container (2026-12-30 and 31). Each time is the
median of three runs. **Mutants** are the ones that tests killed, that survived, or that no test covers. A timeout and a hit limit count as killed, for every tool.

| Sample | mutate.net | The language's own tool | mutate.net's speed |
| --- | ---: | ---: | ---: |
| Calculator, C# | 20.4 s<br>61 s CPU<br>1.37 GB peak<br>604 mutants: 593 killed, 11 survived, 0 not covered<br>44 of the kills by a time or hit limit | Stryker.NET 5.2.0: 4 min 16 s<br>692 s CPU<br>4.54 GB peak<br>371 mutants: 362 killed, 9 survived, 0 not covered<br>14 of the kills by a time or hit limit<br>apart: 20 compile errors, 5 runtime errors | **12.5×** |
| Calculator, F# | 23.9 s<br>77 s CPU<br>1.04 GB peak<br>508 mutants: 490 killed, 18 survived, 0 not covered<br>26 of the kills by a time or hit limit | Mutato 0.9.15: 26.9 s<br>53 s CPU<br>0.93 GB peak<br>302 mutants: 286 killed, 16 survived, 0 not covered<br>9 of the kills by a time or hit limit | **1.1×** |
| Calculator, TypeScript | 33.7 s<br>119 s CPU<br>0.91 GB peak<br>721 mutants: 692 killed, 29 survived, 0 not covered<br>52 of the kills by a time or hit limit | StrykerJS 10.2.0: 38.6 s<br>137 s CPU<br>1.71 GB peak<br>654 mutants: 623 killed, 31 survived, 0 not covered<br>38 of the kills by a time or hit limit | **1.1×** |
| Calculator, Rust | 16.4 s<br>42 s CPU<br>0.37 GB peak<br>396 mutants: 384 killed, 11 survived, 1 not covered<br>16 of the kills by a time or hit limit<br>apart: 5 compile errors | cargo-mutants 27.1.0: 2 min 24 s<br>519 s CPU<br>13.05 GB peak<br>386 mutants: 374 killed, 12 survived, 0 not covered<br>14 of the kills by a time or hit limit<br>apart: 4 compile errors | **8.8×** |
| Calculator, Go | 4.1 s<br>10 s CPU<br>0.57 GB peak<br>232 mutants: 223 killed, 9 survived, 0 not covered<br>9 of the kills by a time or hit limit | Gremlins 0.9.2: 25.5 s<br>92 s CPU<br>5.68 GB peak<br>227 mutants: 218 killed, 9 survived, 0 not covered<br>9 of the kills by a time or hit limit | **6.2×** |
| Calculator, Python | 20.4 s<br>59 s CPU<br>0.43 GB peak<br>806 mutants: 766 killed, 30 survived, 10 not covered<br>13 of the kills by a time or hit limit | mutmut 3.10.0: 65.7 s<br>213 s CPU<br>1.79 GB peak<br>755 mutants: 717 killed, 38 survived, 0 not covered<br>11 of the kills by a time or hit limit | **3.2×** |
| Calculator, Java | 21.5 s<br>58 s CPU<br>0.85 GB peak<br>313 mutants: 304 killed, 9 survived, 0 not covered<br>9 of the kills by a time or hit limit<br>apart: 1 compile error | PIT 1.24.0: 20.2 s<br>67 s CPU<br>3.92 GB peak<br>268 mutants: 260 killed, 8 survived, 0 not covered<br>5 of the kills by a time or hit limit | **0.9×** |
| Calculator, C | 3.4 s<br>8 s CPU<br>0.50 GB peak<br>457 mutants: 421 killed, 31 survived, 5 not covered<br>10 of the kills by a time or hit limit<br>apart: 2 compile errors | Mull 0.40.0: 1.2 s<br>3 s CPU<br>0.15 GB peak<br>214 mutants: 196 killed, 18 survived<br>4 of the kills by a time or hit limit | **0.4×** |
| Calculator, C++ | 33.0 s<br>108 s CPU<br>1.75 GB peak<br>385 mutants: 359 killed, 26 survived, 0 not covered<br>9 of the kills by a time or hit limit<br>apart: 2 compile errors | Mull 0.40.0: 15.2 s<br>46 s CPU<br>0.96 GB peak<br>165 mutants: 146 killed, 19 survived<br>8 of the kills by a time or hit limit | **0.5×** |
| Calculator, PHP | 10.4 s<br>21 s CPU<br>0.13 GB peak<br>613 mutants: 580 killed, 33 survived, 0 not covered<br>17 of the kills by a time or hit limit | Infection 0.35.16: 17.7 s<br>65 s CPU<br>0.15 GB peak<br>509 mutants: 484 killed, 25 survived<br>6 of the kills by a time or hit limit | **1.7×** |
| Bank, C# `Bank.Application` | 94.9 s<br>260 s CPU<br>2.17 GB peak<br>3,477 mutants: 2,823 killed, 597 survived, 57 not covered<br>2 of the kills by a time or hit limit | Stryker.NET 5.2.0: 17 min 1 s<br>331 s CPU<br>2.42 GB peak<br>2,550 mutants: 1,932 killed, 567 survived, 51 not covered<br>apart: 42 compile errors | **10.8×** |
| Bank, F# `Bank.Application` | 74.7 s<br>228 s CPU<br>1.90 GB peak<br>2,939 mutants: 2,410 killed, 479 survived, 50 not covered | Mutato 0.9.15: 71.3 s<br>91 s CPU<br>1.80 GB peak<br>1,869 mutants: 1,482 killed, 361 survived, 26 not covered | **1.0×** |
| Bank, TypeScript React module | 2 min 13 s<br>378 s CPU<br>1.01 GB peak<br>448 mutants: 386 killed, 57 survived, 5 not covered | StrykerJS 10.2.0: 2 min 35 s<br>420 s CPU<br>0.93 GB peak<br>368 mutants: 326 killed, 38 survived, 4 not covered<br>apart: 2 runtime errors | **1.2×** |
| Bank, TypeScript Angular module | 39.7 s<br>135 s CPU<br>3.85 GB peak<br>270 mutants: 265 killed, 3 survived, 2 not covered<br>2 of the kills by a time or hit limit |  |  |
| Bank, Rust | 68.3 s<br>47 s CPU<br>0.38 GB peak<br>2,204 mutants: 1,758 killed, 358 survived, 88 not covered<br>apart: 163 compile errors | cargo-mutants 27.1.0: 16 min 46 s<br>3,056 s CPU<br>0.84 GB peak<br>2,017 mutants: 1,627 killed, 390 survived, 0 not covered<br>apart: 207 compile errors | **14.7×** |
| Bank, Go | 59.6 s<br>49 s CPU<br>0.45 GB peak<br>1,692 mutants: 1,356 killed, 298 survived, 38 not covered<br>14 of the kills by a time or hit limit<br>apart: 1 compile error | Gremlins 0.9.2: 2 min 29 s<br>503 s CPU<br>1.47 GB peak<br>1,648 mutants: 1,110 killed, 351 survived, 187 not covered<br>9 of the kills by a time or hit limit<br>apart: 5 runtime errors | **2.5×** |
| Bank, Python | 4 min 19 s<br>543 s CPU<br>0.70 GB peak<br>9,176 mutants: 7,786 killed, 1,197 survived, 193 not covered | mutmut 3.10.0: 5 min 35 s<br>593 s CPU<br>0.26 GB peak<br>8,247 mutants: 7,049 killed, 1,114 survived, 84 not covered | **1.3×** |
| Bank, Java | 80.4 s<br>84 s CPU<br>1.80 GB peak<br>2,350 mutants: 1,949 killed, 289 survived, 112 not covered<br>12 of the kills by a time or hit limit<br>apart: 3 compile errors | PIT 1.24.0: 2 min 37 s<br>460 s CPU<br>1.13 GB peak<br>1,975 mutants: 1,671 killed, 216 survived, 88 not covered | **2.0×** |
| Bank, C | 56.5 s<br>47 s CPU<br>0.36 GB peak<br>3,474 mutants: 2,719 killed, 562 survived, 193 not covered<br>16 of the kills by a time or hit limit | Mull 0.40.0: 13 min 33 s<br>135 s CPU<br>0.17 GB peak<br>1,739 mutants: 1,393 killed, 346 survived<br>8 of the kills by a time or hit limit | **14.4×** |
| Bank, C++ | 5 min 48 s<br>973 s CPU<br>1.94 GB peak<br>2,511 mutants: 2,013 killed, 375 survived, 123 not covered<br>20 of the kills by a time or hit limit<br>apart: 28 compile errors | Mull 0.40.0: 7 min 57 s<br>540 s CPU<br>1.04 GB peak<br>689 mutants: 571 killed, 118 survived<br>16 of the kills by a time or hit limit | **1.4×** |
| Bank, PHP | 95.8 s<br>114 s CPU<br>0.20 GB peak<br>4,760 mutants: 3,721 killed, 851 survived, 188 not covered<br>11 of the kills by a time or hit limit | Infection 0.35.16: 4 min 2 s<br>364 s CPU<br>0.30 GB peak<br>3,836 mutants: 3,109 killed, 727 survived<br>2 of the kills by a time or hit limit | **2.5×** |

The Bank's integration tests wait for a simulated database. mutate.net adds processes when that leaves cores idle, in every
language. Java, C, C++ and PHP are experimental. Mull is faster than mutate.net
on the C and C++ Calculator, with fewer than half as many mutants, and PIT is level on the Java one. Mull and Infection leave out mutants that no test reaches, so their scores are about tested code only.
Next to [Mutato](https://mutato.dev/) 0.9.15, a new C# and F# tool, the times are close on six of seven runs, and Mutato is faster on `Bank.Application` with unit tests alone. It makes 36 to 42% fewer mutants
([numbers](docs/benchmarks.md#next-to-mutato)).

Integration tests kill mutants that the unit tests let through: on the C# `Bank.Application` 146 of 329, and the score goes from
33.9% to 81.2%. The same table for every language, how alike the mutant counts are, and the method are in
[docs/benchmarks.md](docs/benchmarks.md#the-two-samples-in-every-language).

### mutate.net on its own code

The whole solution, every project mutated with mutate.net and tested by its own xUnit v3 tests (2026-12-24): **24,109 of 24,279 mutants
killed, 99.3%**.

| Project | Mutants | Killed | Survived | Score |
| --- | ---: | ---: | ---: | ---: |
| `Mutate.Core` | 4,589 | 4,575 | 14 | 99.69% |
| `Mutate.Mtp` | 2,151 | 2,114 | 37 | 98.28% |
| `Mutate.CSharp` | 5,731 | 5,651 | 80 | 98.60% |
| `Mutate.FSharp` | 3,033 | 3,030 | 3 | 99.90% |
| `Mutate.JavaScript` | 509 | 509 | 0 | 100.00% |
| `Mutate.Rust` | 539 | 539 | 0 | 100.00% |
| `Mutate.Go` | 454 | 454 | 0 | 100.00% |
| `Mutate.Python` | 725 | 725 | 0 | 100.00% |
| `Mutate.Cli` | 4,745 | 4,739 | 6 | 99.87% |
| `Mutate.Tool` | 12 | 12 | 0 | 100.00% |
| `Mutate.Dashboard` | 1,364 | 1,363 | 1 | 99.93% |
| `Mutate.Runtime` | 427 | 398 | 29 | 93.21% |
| **All** | **24,279** | **24,109** | **170** | **99.30%** |

Apart, not counted as mutants: 249 timeouts, 180 hit limits, 190 compile errors and 13 runtime errors.
In the next run, with the code of preview8, 40,509 of 40,726 mutants were killed (99.5%). Of the 217 that were left,
90 are killed since 2026-12-27 and 4 are no longer in the code. Each of the other 123 is in
[docs/self-mutation.md](docs/self-mutation.md), with the reason.

### Earlier runs

Whole runs, start to report, on one machine: an Intel Core i7-11700K (8 cores / 16 threads), 80 GB DDR4-3200,
NVMe SSD. **Windows** is Windows 11 Pro (build 26300); **Linux** is Ubuntu 24.04 under WSL 2 on the same machine,
which this machine's `.wslconfig` limits to **8 logical processors** (Windows sees 16). Each language runs next to
its own established mutation tool. The tools' mutator sets differ; mutate.net generates at least as many mutants as
the other tool on each project. Small projects are the median of 5 runs after a warm-up run; the large ones say
when they are one run. The Calculator and the other small samples in these tables are not the two samples above: they are the
small projects that are now in `tests/fixtures`.

Each cell shows wall time, CPU time of all processes, peak memory of all processes, and mutants (with killed or
caught, timeouts and compile errors where measured; a kill is never a timeout). These runs are from before preview7 stopped
counting timeouts and compile errors as mutants, so the number of mutants includes them. **Wall time** is how long the run takes on the clock. **CPU time** is processor time added
up over every core and every process the run starts, in core-seconds: 8 s wall at 30 s CPU means about 3.75 cores
were busy on average. **Peak memory** is the largest sum of every live process's working set (Windows) or resident
set (Linux). Process counts, per-phase CPU and allocations, and how each figure was measured are in
[docs/benchmarks.md](docs/benchmarks.md).

How mutate.net compares with the other .NET mutation tools on NuGet (stryker-netx, FrameShift, Walker, Faultify
and more) and with StrykerJS, by features, mutators and speed, and what it could adopt from them, is in
[docs/comparison.md](docs/comparison.md).

The features of each preview, and which are done, are in [docs/release-plan.md](docs/release-plan.md).

In these runs mutate.net started one test host per two logical processors: 8 on Windows here, 4 under this WSL.
C# runs now start one per core (see [Phase timings, test stages and host count](#phase-timings-test-stages-and-host-count)). The other tools
use their own defaults (cargo-mutants runs with `-j 8`).

### C#

| App | OS | mutate.net (`dotnet mutate`) | Stryker.NET 5.2.0 |
| --- | --- | ---: | ---: |
| Calculator sample | Windows | 6.5 s wall<br>13.9 s CPU<br>693 MB peak<br>29 mutants, 15 killed | 10.1 s wall<br>21.8 s CPU<br>691 MB peak<br>26 mutants, 9 killed |
| Calculator sample | Linux | 7.4 s wall<br>12.1 s CPU<br>926 MB peak<br>29 mutants, 15 killed | 10.4 s wall<br>16.8 s CPU<br>884 MB peak<br>26 mutants, 9 killed |

preview7, with every feature together, on another machine (a 4 vCPU Linux container), so compare these
rows only with each other. Timeouts and compile errors are not mutants, so they are not in the mutants tested:

| Project | mutate.net 1.0.0-preview7 | Stryker.NET 5.2.0 | mutate.net's speed |
| --- | ---: | ---: | ---: |
| Bank.Application, 368 tests | 183.4 s wall<br>3,219 mutants tested, 2,427 killed<br>16 timeouts, 0 compile errors | 974.4 s wall<br>2,411 mutants tested, 1,526 killed<br>0 timeouts, 42 compile errors | 5.3× |
| Calculator sample | 5.4 s wall<br>28 mutants tested, 22 killed<br>2 timeouts, 2 compile errors | 10.9 s wall<br>18 mutants tested, 13 killed<br>0 timeouts, 1 compile error | 2.0× |
| CsCheck sample | 15.5 s wall<br>107 mutants tested, 90 killed<br>1 timeout, 0 compile errors | 14.0 s wall<br>39 mutants tested, 33 killed<br>0 timeouts, 1 compile error | 0.9× |
| FsCheck sample | 5.6 s wall<br>45 mutants tested, 39 killed<br>0 timeouts, 0 compile errors | 10.0 s wall<br>19 mutants tested, 17 killed<br>0 timeouts, 1 compile error | 1.8× |

The Bank with every test framework, with bUnit and with architecture tests is in
[docs/benchmarks.md](docs/benchmarks.md#one-project-every-kind-of-net-test). An `arch.*` mutant of an
[architecture test](docs/architecture-tests.md) costs about 0.26 s, because each needs a test process of its own. CPU, memory
and preview6 next to it are in [docs/benchmarks.md](docs/benchmarks.md#100-preview7-every-feature-together).

Stryker.NET ran with `--test-runner mtp`. The standalone `mutate.exe`, the cached and incremental runs, and per-phase CPU and allocations
are in [docs/benchmarks.md](docs/benchmarks.md#whole-runs).

### JavaScript/TypeScript

| App | OS | mutate.net (Babel engine) | mutate.net (Rust engine) | StrykerJS 10.2.0 |
| --- | --- | ---: | ---: | ---: |
| TypeScript on Vitest | Windows | 8.0 s wall<br>30.1 s CPU<br>1.74 GB peak<br>46 mutants | 8.0 s wall<br>29.4 s CPU<br>1.73 GB peak<br>46 mutants | 8.9 s wall<br>25.2 s CPU<br>1.41 GB peak<br>45 mutants |
| TypeScript on Vitest | Linux | 7.1 s wall<br>17.9 s CPU<br>1.06 GB peak<br>46 mutants, 28 killed, 2 timeouts | 7.0 s wall<br>17.8 s CPU<br>1.05 GB peak<br>46 mutants, 28 killed, 2 timeouts | 3.5 s wall<br>12.7 s CPU<br>1.42 GB peak<br>45 mutants, 28 killed, 1 timeout |
| TypeScript on Jest | Windows | 9.5 s wall<br>44.9 s CPU<br>3.09 GB peak<br>46 mutants | 9.6 s wall<br>44.7 s CPU<br>3.08 GB peak<br>46 mutants | 13.9 s wall<br>87.8 s CPU<br>5.91 GB peak<br>45 mutants |
| TypeScript on Jest | Linux | 7.9 s wall<br>20.6 s CPU<br>1.97 GB peak<br>46 mutants, 28 killed, 2 timeouts | 7.7 s wall<br>20.5 s CPU<br>1.96 GB peak<br>46 mutants, 28 killed, 2 timeouts | 5.5 s wall<br>24.8 s CPU<br>3.17 GB peak<br>45 mutants, 28 killed, 1 timeout |

StrykerJS ran with `coverageAnalysis: perTest` and no type checker, as mutate.net does not type-check by default
(`--ts-checker` turns it on).
**StrykerJS was faster on Linux** in these runs. They are from before the hit limit of preview5, so mutate.net waited 5 s for
each of the sample's two endless loops. With preview7 it is level on Vitest and 2.3× as fast on Jest on this small project, as the
next table shows.

preview7 runs every test runner StrykerJS supports. These rows are from another machine, a 4 vCPU
Linux container with the default 2 processes at once, so compare them only with each other. Same calculator and 7 tests,
median of 5 runs (command: 3), 28 mutants killed by both tools on every runner (mutate.net also stopped 2 endless loops,
StrykerJS 1):

| Test runner | mutate.net 1.0.0-preview7 | StrykerJS 10.2.0 | mutate.net's speed |
| --- | ---: | ---: | ---: |
| Vitest 5 | 3.1 s wall<br>6.2 s CPU<br>513 MB peak | 3.1 s wall<br>7.8 s CPU<br>759 MB peak | 1.0× |
| Jest 30 | 2.9 s wall<br>6.4 s CPU<br>649 MB peak | 6.6 s wall<br>19.0 s CPU<br>2.02 GB peak | 2.3× |
| Mocha 12 | 1.5 s wall<br>3.1 s CPU<br>376 MB peak | 2.2 s wall<br>5.2 s CPU<br>528 MB peak | 1.5× |
| Jasmine 7 | 1.0 s wall<br>1.6 s CPU<br>351 MB peak | 1.9 s wall<br>4.2 s CPU<br>479 MB peak | 1.9× |
| Karma, Chromium | 3.2 s wall<br>5.4 s CPU<br>2.34 GB peak | 11.4 s wall<br>11.0 s CPU<br>4.81 GB peak | 3.6× |
| Cucumber 12 | 1.5 s wall<br>2.4 s CPU<br>407 MB peak | 2.3 s wall<br>5.1 s CPU<br>551 MB peak | 1.5× |
| Tap (`node:test`) | 3.0 s wall<br>7.4 s CPU<br>350 MB peak | 3.0 s wall<br>8.7 s CPU<br>716 MB peak | 1.0× |
| Command, `npm test` | 16.9 s wall<br>44.0 s CPU<br>796 MB peak | 13.2 s wall<br>33.7 s CPU<br>958 MB peak | 0.8× |

The command runner was slower because mutate.net ran 2 commands at once in that measurement and StrykerJS 4; `--concurrency 3` makes
them level. Since then it adds processes when cores sit idle. Details are in [docs/benchmarks.md](docs/benchmarks.md#javascripttypescript).

On these small samples the two JavaScript engines take the same time, because running the tests dominates. The
engine only matters on large code bases (Windows):

| Engine alone, Vitest's 65-file bundle (83,098 mutants) | Wall time | CPU time | Allocated | Peak memory |
| --- | ---: | ---: | ---: | ---: |
| Babel engine (Node.js) | 41.4 s | 46.6 s | 9.93 GB | 1.21 GB |
| Rust engine (oxc) | 1.34 s | 1.31 s | 1.07 GB | 249 MB |

That is about 30 times faster with a ninth of the allocations.

### Rust

| App | OS | mutate.net (`dotnet mutate`) | cargo-mutants 27.1.0, `-j 8` | cargo-mutants 27.1.0, default (1 job) |
| --- | --- | ---: | ---: | ---: |
| rust-calculator sample | Windows | 2.2 s wall<br>3.75 s CPU<br>226 MB peak<br>59 mutants, 43 killed | 22.2 s wall<br>101.7 s CPU<br>1.45 GB peak<br>58 mutants, 43 caught | 70.7 s wall<br>87.5 s CPU<br>239 MB peak<br>58 mutants |
| rust-calculator sample | Linux | 0.44 s wall<br>0.51 s CPU<br>419 MB peak<br>59 mutants, 43 killed | 3.8 s wall<br>16.5 s CPU<br>3.45 GB peak<br>58 mutants, 43 caught | 15.3 s wall<br>12.0 s CPU<br>476 MB peak<br>58 mutants, 43 caught |
| strsim 0.11.1 | Windows | 16.4 s wall<br>99.2 s CPU<br>269 MB peak<br>369 mutants, 226 killed, 4 timeouts, 3 compile errors | 270.8 s wall<br>2,201 s CPU<br>5.83 GB peak<br>363 mutants, 276 caught, 4 timeouts, 3 unviable | not measured: stopped after about 25 minutes with fewer than half its mutants tested |
| strsim 0.11.1 | Linux | 6.3 s wall<br>32.6 s CPU<br>498 MB peak<br>369 mutants, 226 killed, 4 timeouts, 3 compile errors | 68.9 s wall (one run)<br>440 s CPU<br>9.05 GB peak<br>363 mutants, 276 caught, 4 timeouts, 3 unviable | not measured |

mutate.net builds each test binary once with every mutant in it; cargo-mutants rebuilds the crate for each
mutant. On strsim mutate.net left 92 mutants without coverage, because it does not run doc tests. cargo-mutants does: without them
it catches 224 mutants instead of 276 and takes about half as long, so the strsim rows are not for the same work. Details in [docs/benchmarks.md](docs/benchmarks.md#rust-next-to-cargo-mutants).

### Python

| App | OS | mutate.net, `monitoring` coverage (default) | mutate.net, `switch` coverage | mutmut 3.10.0 |
| --- | --- | ---: | ---: | ---: |
| python-calculator sample | Windows | 2.07 s wall<br>7.0 s CPU<br>65 mutants, 44 killed | 1.88 s wall<br>9.3 s CPU<br>65 mutants, 44 killed | not measured (runs on Windows since 3.9.0, with a new Python process for every mutant) |
| python-calculator sample | Linux | 0.84 s wall<br>1.6 s CPU<br>212 MB peak<br>65 mutants, 44 killed | 0.79 s wall<br>1.7 s CPU<br>211 MB peak<br>65 mutants, 44 killed | 1.21 s wall<br>3.4 s CPU<br>528 MB peak<br>60 mutants, 40 killed |
| more-itertools 11.2.1 (one run) | Windows | 18.5 min wall<br>9,128 s CPU<br>4,766 mutants, 3,418 killed, 362 timeouts | 26.9 min wall<br>11,435 s CPU<br>4,766 mutants, 3,422 killed, 358 timeouts | not measured |
| more-itertools 11.2.1 (one run) | Linux | 44.6 min wall<br>10,431 s CPU<br>13.5 GB peak<br>4,766 mutants, 3,422 killed, 313 timeouts | 58.6 min wall<br>14,189 s CPU<br>12.8 GB peak<br>4,766 mutants, 3,424 killed, 310 timeouts | 20.2 min wall<br>6,695 s CPU<br>39.9 GB peak<br>4,439 mutants, 3,826 killed, 100 timeouts |
| more-itertools 11.2.1, `--concurrency 8` (one run) | Linux | 17.6 min wall<br>7,683 s CPU<br>14.6 GB peak<br>4,766 mutants, 3,420 killed, 343 timeouts | | |

- **Test hosts decide the Linux result.** Under this WSL mutate.net started 4 test hosts while mutmut ran 8
  workers (since preview7 it adds processes when cores sit idle). With `--concurrency 8`, mutate.net takes 17.6 min on more-itertools, faster than mutmut's 20.2 min.
- **Function copies.** The engine writes each module- and class-level function twice: an instrumented copy with
  every mutant behind a `__mutate__(id)` switch, and the original. The original runs until one of that function's
  mutants is active, so tests of other functions run at plain speed. This took the Windows `monitoring` run on
  more-itertools from 24.1 min to 18.5 min.
- **Coverage mode.** `--python-coverage monitoring` (the default; `"pythonCoverage"` in mutate.json) runs a plain
  copy under Python 3.12's `sys.monitoring` and counts a mutant reached when its statement ran; `switch` records
  each switch a test evaluates. On more-itertools the coverage step took 40 s against 85 s on Windows. Both give
  the same score within a few mutants.
- **Windows Python** is the Store build of Python 3.13; Linux runs Python 3.14.4. The CPU figures in this table
  are machine-wide, because Store Python test hosts start outside the measured process tree. Other programs kept
  about 3 cores busy during the Windows more-itertools runs.
- **mutmut** needed a watchdog on more-itertools: it hangs on one `_concurrent_tee` mutant, and the watchdog kills
  any mutant process older than 2 minutes.

Details in [docs/benchmarks.md](docs/benchmarks.md#python-next-to-mutmut).

### Go

| App | OS | mutate.net (`dotnet mutate`) | Gremlins 0.9.2 |
| --- | --- | ---: | ---: |
| go-calculator sample | Windows | 3.1 s wall<br>4.48 s CPU<br>303 MB peak<br>21 mutants, 16 killed | 7.8 s wall<br>26.2 s CPU<br>1.54 GB peak<br>20 mutants, 15 killed |
| go-calculator sample | Linux | 0.39 s wall<br>0.58 s CPU<br>88 MB peak<br>21 mutants, 16 killed | 1.3 s wall<br>5.0 s CPU<br>737 MB peak<br>20 mutants, 15 killed |
| go-udiff 0.4.2 | Windows | 88.2 s wall<br>514.8 s CPU<br>22.10 GB peak<br>870 mutants, 609 killed, 58 timeouts | 812.2 s wall (one run)<br>3,628 s CPU<br>54.02 GB peak<br>861 mutants, 601 killed, 56 timeouts |
| go-udiff 0.4.2 | Linux | 87.3 s wall<br>375.2 s CPU<br>14.00 GB peak<br>870 mutants, 609 killed, 56 timeouts | 90.1 s wall (one run)<br>621.8 s CPU<br>10.71 GB peak<br>861 mutants, 601 killed, 56 timeouts |

Gremlins ran as `gremlins unleash` with its defaults. On go-udiff both tools start many `go test` processes at
once, so peak memory is high for both, and mutants that make the tests loop take each tool until its timeout.
Gremlins is nine times faster on Linux than on Windows, probably because each of its many `go test` processes is expensive to
start there. The Windows runs shared the machine with other benchmarks, so their times vary more. On Linux the two tools take the same time on go-udiff, with mutate.net using 4 test hosts. Details in
[docs/benchmarks.md](docs/benchmarks.md#go-next-to-gremlins).

### Windows, Linux and macOS

mutate.net runs on Windows and Linux. The tables with an OS column name the system of each row; the two samples and the
preview7 tables ran on Linux only. macOS is not tested yet: the .NET tool and the engines are built for it, but no Mac was
available.

The test machine in full, how each number was measured, build times and how to reproduce:
[docs/benchmarks.md](docs/benchmarks.md).

## Help test it

mutate.net has not been tested on a Mac or on real ARM64 hardware, and .NET projects from outside this repository are what it needs most before 1.0.
The [mutation of machine code](docs/native.md#on-macos) works in its own way on macOS, so a try with `--native` helps most there. If you
try it, please send a [test report](https://github.com/rafsanulhasan/mutate.net/issues/new?template=test_report.yml), also when it worked.
There are forms for [bugs](https://github.com/rafsanulhasan/mutate.net/issues/new?template=bug_report.yml) and
[feature requests](https://github.com/rafsanulhasan/mutate.net/issues/new?template=feature_request.yml) too, and
[Discussions](https://github.com/rafsanulhasan/mutate.net/discussions) for questions. All of it is public, so leave out private code.

## Roadmap

Every milestone and its status is in [docs/milestones](docs/milestones/README.md).

- **M2: run the tests.** Warm MTP test hosts in server mode, a per-test coverage pass, run only
  covering tests, stop at the first kill, timeouts. See [docs/milestones/m2.md](docs/milestones/m2.md).
- **M3: incremental runs.** Result cache keyed by mutant and test fingerprints, `--since <git-ref>`,
  HTML and Markdown reports. See [docs/milestones/m3.md](docs/milestones/m3.md).
- **M4: JavaScript/TypeScript.** A second language module and a Vitest runner on the same core.
  See [docs/milestones/m4.md](docs/milestones/m4.md).
- **M5: Jest.** The same engine drives Jest through in-band `runCLI` calls.
  See [docs/milestones/m5.md](docs/milestones/m5.md).
- **M6: the JavaScript engine in Rust.** `rust/mutate-js-core` finds and places the same mutants as the Babel
  engine with oxc, about 30x faster. It ships with the tool and is the default; Babel takes over where it is not
  built or fails (`--js-engine babel` picks Babel). See [docs/milestones/m6.md](docs/milestones/m6.md).
- **M7: Rust.** A Rust language module: mutate-rust-core (syn) places every mutant behind a runtime switch, cargo
  builds the tests once, and each mutant runs only the tests that reach it. See [docs/milestones/m7.md](docs/milestones/m7.md).
- **M8: Go.** A Go language module: mutate-go-core (go/types) places every mutant in a typed closure, each
  package's test binary is built once, and each mutant runs only the tests that reach it. See [docs/milestones/m8.md](docs/milestones/m8.md).
- **M9: Python.** A Python language module: mutate-py-core (tree-sitter) places every mutant behind
  `__mutate__(id)`, pytest workers collect the tests once and run mutant after mutant, and code that runs on
  import gets a fresh process. See [docs/milestones/m9.md](docs/milestones/m9.md).
- **Benchmarks** for C#, JavaScript/TypeScript, Rust, Go and Python on Windows and Linux, next to each language's
  own mutation tool (above).
- **1.0.0-preview5:** an own dashboard, IL mutation for generated code, a portable incremental file, the hit limit
  for endless loops in every language, score thresholds with a failing exit code, killed % against survived % in
  every report, the Stryker report format, JS/TS regex mutators, solution-wide runs and `--test-filter`.
- **1.0.0-preview6:** F# projects; one C# test host per logical core (at most 16),
  raised automatically when the hosts leave cores idle; test stages (`--test-stages`, default 3); `--timings`;
  mutant and time budgets (`--max-mutants`, `--time-budget`, exit code 4); `--ignore-static`; C# equivalent-mutant
  filters; the TypeScript checker (`--ts-checker`); `--format json`, the `github` reporter, `--fail-on-survivors`
  (exit code 5) and `report survivors` / `report mutant`; the `strong` and `all` C# mutator profiles and Stryker.NET's
  mutation levels (`--mutation-level`). See [docs/release-plan.md](docs/release-plan.md).
- **1.0.0-preview7** (released 2026-12-24): VSTest and TUnit projects; every test runner StrykerJS supports; F#
  mutators level with C#; mutators for Blazor components, architecture tests, and FsCheck and CsCheck tests; kill
  confirmation; suggested tests for survivors; TOON and PDF reports; standalone installers for Windows, Linux and macOS;
  the dashboard as a service and container. See [the release notes](docs/release-notes/1.0.0-preview7.md).
- **1.0.0-preview8** (released 2026-12-27): [Java](docs/java.md), [C and C++](docs/c-and-cpp.md), [PHP](docs/php.md) and hand-written [assembly](docs/assembly.md) (experimental);
  opt-in mutants in compiled programs: [WebAssembly](docs/wasm.md), [Java bytecode](docs/java.md#mutating-the-compiled-classes), [LLVM IR](docs/llvm.md) and
  [machine code](docs/native.md) (experimental, not tested on a Mac); mutators for [Playwright.NET](docs/playwright.md), [Razor Pages and MVC views](docs/razor-pages.md),
  [Redux, Fluxor and other stores](docs/stores.md), and [Rx.NET, RxJS, ReactiveUI and other reactive libraries](docs/reactive.md);
  [several projects in one run](docs/several-projects.md); [MAUI, browser WebAssembly and several target frameworks](docs/platforms.md); [settings files](docs/configuration.md); [what stays the same, and support for each language](docs/stability.md)
  for each language and [`.runsettings`](docs/runsettings.md); [code coverage](docs/code-coverage.md) in the reports; a dashboard that adds projects from a folder or any git
  repository, shows runs live and can ask for a sign-in; and [faster .NET runs](docs/performance.md#what-mutato-shows), which also run
  [the likely killers first](docs/performance.md#the-tests-that-matter-first). See [the release notes](docs/release-notes/1.0.0-preview8.md).
- **1.0.0-preview9** (in progress): stability and performance, in six milestones: fixes for the stability gaps; no stale verdicts, with [`--audit`](docs/audit.md) and
  hand-edit tests to prove it; timeouts and hit limits in the score once a second look confirms them (these three are done); two gaps in the C# mutants (texts inside patterns and
  LINQ on `ImmutableArray`), ways to leave mutants out or set their level; faster runs on Vitest and of small C# projects on Windows; and a list of real .NET projects
  that work, with all benchmarks again. Then the score, options, settings and report format are frozen.
  See [the milestone](docs/milestones/README.md#preview-9).
- **1.0.0-preview10** (planned): a public beta for feedback, with SARIF and GitLab reports and an MCP server. Then a release candidate and
  1.0.0. See [the milestone](docs/milestones/README.md#preview-10).
- **Also open:** publish the standalone packages; test on macOS.

## Releases

What changed in each preview is in the [CHANGELOG](CHANGELOG.md) and in [docs/release-notes](docs/release-notes).

- **1.0.0-preview8** (released 2026-12-27): the features listed above. See [the release notes](docs/release-notes/1.0.0-preview8.md).
- **1.0.0-preview7** (released 2026-12-24): VSTest and TUnit, every StrykerJS test runner, Blazor and installers. See
  [the release notes](docs/release-notes/1.0.0-preview7.md).
- **1.0.0-preview6** (released 2026-12-22): F#, agent and CI output, budgets, static mutants, equivalent-mutant
  filters, mutator profiles and Stryker.NET mutation levels, a TypeScript checker, much faster runs on large
  solutions, and consistent C# verdicts. See [the release notes](docs/release-notes/1.0.0-preview6.md).
- **1.0.0-preview5** (released 2026-12-21): see [the release notes](docs/release-notes/1.0.0-preview5.md).
- **1.0.0-preview4:** the C# mutators that closed the gaps with Stryker.NET, regex mutations and condition mutants
  on out variables. **Bug fix:** two mutants that compiled alone but broke definite assignment together
  (`if (true)` with an emptied `{ return -1; }` leaves a variable unassigned) dropped every mutant of the method; now
  they are added one at a time, and only the one that breaks the build is dropped.
- **1.0.0-preview3:** Stryker.NET configs run as they are, `migrate`, runs from a test project's folder, `--verbose`.
- **1.0.0-preview2:** test projects that were never built are built first; Go 1.27; faster Python runs.

## License

[MIT](LICENSE)
