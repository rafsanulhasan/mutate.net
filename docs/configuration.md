# Settings files

Everything a run needs can stand in a file instead of on the command line. There are three ways, and they go together:

| File | Holds |
|---|---|
| `mutate.json` | The settings of every language, and under `"languages"` those of one language. |
| `mutate.<language>.json` | The settings of one language, beside `mutate.json` or alone. |
| `mutate.toon`, `mutate.<language>.toon` | The same as either, in [TOON](#toon-for-ai-agents). |

A `mutate.json` from an earlier version works as before.

## One file for all languages

The examples on this page are for the [Bank sample](../samples/Bank/csharp), which has C# projects in `src` and a React app in `web/payments`.

```json
{
  "$schema": "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.schema.json",
  "reporters": ["json", "html"],
  "thresholds": { "high": 80, "low": 60, "break": 50 },
  "languages": {
    "csharp": {
      "projects": ["src/Bank.Domain", "src/Bank.Application"],
      "testProjects": ["tests/**/*.csproj"],
      "mutatorProfile": "strong"
    },
    "javascript": {
      "project": "web/payments/package.json",
      "testRunner": "vitest",
      "thresholds": { "break": 70 }
    }
  }
}
```

The languages are `csharp`, `fsharp`, `javascript` (TypeScript too), `python`, `go`, `rust`, `java`, `cpp` (C, C++ and assembly) and `php`.

## One file for each language

`mutate.csharp.json` holds what would stand under `"csharp"` above:

```json
{
  "$schema": "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.csharp.schema.json",
  "project": "src/Bank.Application/Bank.Application.csproj",
  "mutatorProfile": "strong"
}
```

`dotnet mutate init` writes a `mutate.json`, and `dotnet mutate init --language csharp` a `mutate.csharp.json`. The `$schema` line lets editors
complete and check the file.

## Which setting wins

From strongest to weakest:

1. the command line,
2. `mutate.<language>.json`,
3. the language's part of `mutate.json`,
4. the top level of `mutate.json`,
5. the default.

- An object (`thresholds`, `dashboard`, `msBuildProperties`) is merged: in the example above, JavaScript has `break` 70 and keeps `high` 80.
- A list or any other value replaces the weaker one. Lists do not add up.
- `null` brings the default back.
- A setting unsets the ones it takes the place of: `project`, `projects` and `solution`; `mutatorProfile` and `mutationLevel`; `wasm`, `native` and `llvm`.
- On the command line, `--exclude-mutator`, `--include-mutator`, `--disable-equivalent-filter` and `--property` add to the files, as before.

Paths are relative to the folder of the file. A setting that does not exist, or that is not for that language, has no effect, and the run
says so.

The path in `runSettings` names a [`.runsettings` file](runsettings.md) for the C# and F# tests, or is `none`.

## Which language a run uses

The language of the project that you name with `--project` or `--solution`; otherwise of the project that the settings name; otherwise of
the project in the current folder.

When the settings name projects in more than one language, one run mutates them all and writes one report
([several projects in one run](several-projects.md)). `--language` keeps it to one:

```powershell
dotnet mutate                        # every language the settings name
dotnet mutate --language javascript  # only that one
```

In a run of several languages:

- Each project uses the settings of its language. C# and F# projects are tested together, so they share those of C#, except `mutate`,
  the mutator settings and `testProjects`, which F# can have for itself.
- The top level says what the whole run does: `output`, `reporters`, `thresholds`, `failOnSurvivors`, `maxMutants`, `timeBudget`,
  `dashboard`. A run of only C# and F# takes these from C#'s settings.
- A language with a `break` of its own, or with `failOnSurvivors`, is judged by it as well. The run fails when the whole or one language fails.
- `project`, `projects` or `solution` in a language's part takes the place of that language's projects at the top level. The other languages keep theirs.
- `wasm`, `native` and `llvm` are runs of their own, so settings that name them together with projects of other languages need `--language`.

## Which files are read

- Without `--config`: `mutate.json` or `mutate.toon` in the current folder, and the language files beside it. A `stryker-config.json` is
  read only when there are none of these.
- `--config ci/mutate.json`: that file and the language files in its folder.
- `--config mutate.csharp.json`: only that file, for that language.
- `--config` with any other name, such as `mutate.payments.json`: only that file.

`--verbose` prints the files that a run used.

## TOON, for AI agents

[TOON](https://github.com/toon-format/spec) is a shorter form of JSON for language models. A file that ends in `.toon` takes the same settings
with the same names:

```
reporters[2]: json,html
thresholds:
  break: 50
languages:
  csharp:
    project: src/Bank.Application/Bank.Application.csproj
    mutate[2]: **/*.cs,!Statements/**
    mutatorProfile: strong
  javascript:
    project: web/payments/package.json
    testRunner: vitest
```

- The number in brackets is the number of items; a wrong one is an error that names the line.
- A list with one item is a list too: `mutate[1]: **/*.cs`.
- Indent with two spaces. A line that starts with `#` is a comment.
- Put a value that holds a colon, a comma, a quote, a bracket or a backslash in quotes, and write `\\` for a backslash in them.
- `dotnet mutate init --config mutate.toon` writes a first one.

A folder can hold `mutate.json` and `mutate.go.toon` together, but not `mutate.json` and `mutate.toon`: the run stops and asks you to
keep one. mutate.net follows version 4.4 of the TOON specification in its strict mode.

## All settings

A name with a dot is inside an object: `thresholds.break` is `"thresholds": { "break": 60 }`. Where the option starts with `--no-`, the setting is on by default
and `false` turns it off. The [schema](../schema/mutate.schema.json) has the same list for editors, and `dotnet mutate --help` says more about each option.

| Setting | Option | What it does |
| --- | --- | --- |
| `project` | `--project` | The project to mutate, relative to the config file. |
| `projects` | `--project`, repeated | Several projects to mutate in one run with one report, relative to the config file: project files of any language, folders with one, or globs (`src/**/*.csproj`); a leading `!` excludes. A test project stands for the projects it references. With `solution`, the C# and F# projects of it to mutate. |
| `wasm` | `--wasm` | Compiled WebAssembly modules to mutate instead of the project's sources, relative to the config file. A glob (`target/wasm32-wasip1/**/*.wasm`) takes the newest build of each module. |
| `native` | `--native` | Programs in machine code (Linux or macOS on x64 or Arm64, Windows on x64) to mutate instead of the project's sources, relative to the config file. A glob (`target/debug/**/shop-*`) takes the newest build of each program. |
| `llvm` | `--llvm` | The command that builds the project's tests with clang or cargo (`cargo test --no-run`). It runs once, in the project's folder, and the LLVM IR its compilers make is mutated instead of the project's sources. |
| `llvmProgram` | `--llvm-program` | With `llvm`: globs of the built programs with the tests, relative to the project's folder. Empty: the Rust and GoogleTest ones, or the only program. |
| `solution` | `--solution` | A .sln or .slnx, relative to the config file: mutate every C# and F# project in it that is not a test project, and write one report. Takes the place of `project`. |
| `projectFilter` | `--project-filter` | For a run over a solution or several projects: globs of the projects to mutate, matched against the project's path relative to the solution's folder (without one, the config's) or its name; a leading `!` excludes. Empty: every one that is not a test project. |
| `output` | `--output` | Where the mutated assembly and the report go, relative to the config file. |
| `mutate` | `--mutate` | File globs to mutate; a leading `!` excludes, and lines at the end limit it to those: `Domain/Money.cs:10-40`. |
| `excludeMutators` | `--exclude-mutator` | Mutator ids or `group.*` patterns to skip. |
| `ignoreMethods` | `--ignore-method` | For C# and F#: methods whose calls get no mutants, nor their arguments: `*Log*`, `Console.Write*`, `ArgumentException.ctor`. |
| `includeMutators` | `--include-mutator` | Opt-in mutator ids or `group.*` patterns to run on top of `mutatorProfile`. |
| `mutatorProfile` | `--mutator-profile` | For C# and F#: default, strong (adds the opt-in mutators) or all (adds the noisiest constant mutators too). Null: default. |
| `mutationLevel` | `--mutation-level` | For C# and F#: Stryker.NET's mutation level, Basic, Standard, Advanced or Complete, used instead of `mutatorProfile`. Null: the profile decides. |
| `keepEquivalent` | `--keep-equivalent` | C#: keep mutants the equivalent-mutant filters prove cannot change behaviour (default false: they are dropped and counted). |
| `disableEquivalentFilters` | `--disable-equivalent-filter` | C#: equivalent-mutant filter ids (or `equivalent.*`) to turn off. |
| `testProjects` | `--test-project` | For C# and F#: test projects to run, relative to the config file: project files, folders with one, or globs; a leading `!` excludes. Each runs for the projects it references. Empty: the test projects that reference the project. |
| `testRunner` | `--test-runner` | For JavaScript projects: vitest, jest, mocha, jasmine, karma, cucumber, tap or command. Null picks it from package.json. |
| `testRunnerConfig` | `--test-runner-config` | For Mocha, Jasmine, Karma and Cucumber: the test runner's config file, relative to the project. Null: the one the runner finds itself. |
| `testCommand` | `--test-command` | For the command test runner: the shell command that runs the tests (null: npm test). Setting it selects that runner. |
| `testFiles` | `--test-files` | For the tap test runner: globs of the test files. Empty: files in test folders and `*.test.*` or `*.spec.*` files. |
| `testNodeArgs` | `--test-node-args` | For Mocha, Jasmine, Karma, Cucumber and Tap: Node.js options for the test processes, such as --import tsx. |
| `jsEngine` | `--js-engine` | For JavaScript projects: rust or babel, the engine that finds and places mutants. Null takes Rust when it is built for this platform. |
| `checker` | `--checker` | For JavaScript/TypeScript projects: typescript type-checks every mutant with the project's own TypeScript and its tsconfig.json, and reports those that do not compile as compile errors without testing them. Null or none: no checker. |
| `pythonCoverage` | `--python-coverage` | For Python projects: monitoring or switch, how the coverage pass finds the mutants each test reaches. Null: monitoring (switch before Python 3.12). |
| `ilMutation` | `--il` | For C#: off (default), generated (also mutate generated code in IL) or all (mutate every method in IL instead of in source). |
| `bytecodeMutation` | `--bytecode` | For Java: off (default), generated (also mutate generated code, and Kotlin, Scala and Groovy, in the compiled classes) or all (mutate everything in the compiled classes instead of in source). |
| `concurrency` | `--concurrency` | How many test hosts run mutants at once. |
| `timeoutFactor` | `--timeout-factor` | A mutant's time limit is its covering tests' baseline time times this, plus `timeoutMs`. |
| `timeoutMs` | `--timeout-ms` | Milliseconds added to every mutant's time limit. |
| `thresholds.high` | `--threshold-high` | The lowest good score (default 80). |
| `thresholds.low` | `--threshold-low` | The lowest score that is only a warning (default 60). |
| `thresholds.break` | `--break-at` | A score below this fails the run with exit code 3; 0 or unset never fails. |
| `hitLimitFactor` | `--hit-limit-factor` | A mutant's hit limit is how often the coverage pass reached its code times this (at least 1000); past it the mutant is stopped at once as a hit limit, not as a timeout. 0 turns it off. |
| `loopDetection` | `--loop-detection` | What stops a mutant that does not end: both (the default), hit-limit (with a time limit of 2 minutes, so a deadlock cannot hang the run) or timeout. |
| `maxMutants` | `--max-mutants` | Test at most this many mutants, spread over files and mutator groups; the rest are left untested and the run is incomplete. |
| `timeBudget` | `--time-budget` | How long the mutant phase may run, such as 90s, 5m, 1h30m or a number of seconds; no new mutant starts after it, and the run is incomplete. |
| `ignoreStatic` | `--ignore-static` | Don't test static mutants (code that runs once per process: static initializers, module top-level code, import-time code, Go init); they are Ignored and leave the score. |
| `confirmKills` | `--confirm-kills` | Run each killing test again on the original code after the mutant phase, and test again without it every mutant a test that fails there killed. |
| `confirmRuns` | `--confirm-runs` | How many times `confirmKills` runs the killing tests on the original code (default 2). |
| `audit` | `--audit` | The share of the mutants, in percent, to test again after the run with every test in a fresh process, to check the verdicts. |
| `testStages` | `--test-stages` | The most run requests a mutant's covering tests are split into, fastest first, each next one only when nothing failed yet (default 3; 1 runs them in one request). |
| `timings` | `--timings` | Print where the run spent its time, phase by phase, at the end. |
| `reporters` | `--reporter` | Reports to write: json, html, markdown, stryker, toon, pdf, github, and dashboard (an upload). Empty: json and html. |
| `testFilter` | `--test-filter` | C# and F#: run only the tests this selects, in dotnet test --filter syntax (FullyQualifiedName~Orders, Category=Fast, ...) or as a comma-separated list of names with * wildcards. |
| `runSettings` | `--runsettings` | C# and F#: a .runsettings file for every test project, relative to this file, or none to ignore the one that a project names itself. Default: the project's own, from RunSettingsFilePath. |
| `propertySeed` | `--property-seed` | The seed FsCheck and CsCheck tests generate their inputs from, a whole number (default 0), or random to leave them random. |
| `playwrightTimeoutMs` | `--playwright-timeout-ms` | How long Playwright for .NET waits by default for an element or a page, in milliseconds (default 5000); 0 leaves its own 30 seconds. A time the tests set themselves still applies. |
| `guards` | `--no-guards` | C# and F#: add guards to the mutated assembly, which find endless loops and endless recursion that no mutant is in (default true). With `loopDetection` `timeout` there are none. |
| `precompile` | `--no-precompile` | C# and F#: compile the copy of the tests to machine code ahead of time, so that new test processes start faster (default true). The first run fetches the compiler, a NuGet package of 26 MB, and goes on without it when that fails. |
| `codeCoverage` | `--no-code-coverage` | Measure the line, branch and method coverage of the original code for the reports, with one more run of the tests next to the rest of the run, where the language's tools can (default true). |
| `architectureTests` | `--architecture-tests` | C#: tests to treat as architecture tests besides those that use NetArchTest or ArchUnitNET (rules written with plain reflection, say), in the syntax of `testFilter`. |
| `dashboard.baseUrl` | `--dashboard-url` | The dashboard's address, such as https://mutate.example.com. |
| `dashboard.project` | `--dashboard-project` | The project name, such as github.com/owner/repo. Null: from CI variables or the git remote. |
| `dashboard.version` | `--dashboard-version` | The version: a branch, tag or commit. Null: from CI variables or the current git branch. |
| `dashboard.module` | `--dashboard-module` | An optional module, for repositories that upload one report per project. |
| `dashboard.live` | `--dashboard-live` | Send the results to the dashboard while the run goes on (turns the dashboard reporter on). Null or false: only the finished report. |
| `dashboard.liveTransport` | `--dashboard-live-transport` | How live results travel: auto (default; the best there is), websocket, or http where a proxy lets nothing else through. |
| `since` | `--since` | Only test mutants in files changed since this git ref (others keep cached verdicts or are ignored). |
| `incremental` | `--incremental` | Reuse verdicts from (and write) the portable incremental file, which can be committed or kept in a CI cache. Null or false: only the local result cache in the output folder. |
| `incrementalFile` | `--incremental-file` | The incremental file, relative to the config file (default: mutate-incremental.json). Setting it turns `incremental` on unless that is false. |
| `format` | `--format` | text (default) or json: with json, progress goes to stderr and one JSON summary of the run is printed on stdout at the end, for agents and CI. |
| `failOnSurvivors` | `--fail-on-survivors` | Exit with code 5 when any mutant survived (after the other checks pass), except those that `.editorconfig` makes a suggestion or silent. |
| `targetFrameworks` | `--framework` | C#, F#: the target frameworks to run the tests on, such as net10.0, or all for every one that the test projects have and this machine can run. Empty: the best one. |
| `msBuildProperties` | `--property` | MSBuild global properties for loading the project (Configuration, TargetFramework, ...). |

How much a survivor weighs, and mutants to leave out by file, can also stand in [`.editorconfig`](leaving-mutants-out.md#levels-in-editorconfig).
