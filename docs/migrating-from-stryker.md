# Migrating from Stryker.NET

mutate.net can run your Stryker.NET setup as it is, and it can convert it to its own `mutate.json` files. This guide
covers both, how each Stryker setting maps, and what does not carry over yet.

## 1. Install

```shell
dotnet tool install --global dotnet-mutate --prerelease
```

Test projects run on Microsoft.Testing.Platform (xUnit v3, MSTest, NUnit, TUnit) or on VSTest (xUnit v2, NUnit,
MSTest, with Microsoft.NET.Test.Sdk 17 or later). mutate.net detects which, so there is no `--test-runner` to set.
A `.runsettings` file that the test project names (`RunSettingsFilePath`) is used; see [runsettings.md](runsettings.md).

## 2. Run with your Stryker config as it is

Run `dotnet mutate` where you ran `dotnet stryker`, usually the test project's folder:

```shell
cd samples/Bank/csharp/tests/Bank.Application.UnitTests
dotnet mutate
```

- With no `mutate.json` there, `stryker-config.json` is read and converted in memory for that run. No file is
  written and the Stryker file is not changed. The run prints the conversion and every setting it dropped.
- In a folder whose only project is a test project, mutate.net mutates the project that test project references,
  as Stryker does.
- A focused config is passed with `-f` or `--config-file`, as with Stryker, or with `-c` / `--config`:

```shell
dotnet mutate -f stryker-config.payments.json
```

A file counts as a Stryker config when its name starts with `stryker` or it has a top-level `"stryker-config"`
object, so focused configs with any name work.

### Where the config's paths are read from

Stryker.NET reads the relative paths in its config from its *base path*, the folder `dotnet stryker` runs in, not
from the config file's folder. mutate.net reads a Stryker config the same way, so a config that runs with Stryker
runs here unchanged, from the same folder:

```shell
# build/stryker/stryker-config.json, with paths from the repository root:
#   "solution": "Bank.slnx", "project": "Bank.Domain.csproj",
#   "test-projects": ["tests/Bank.Domain.XunitV3.Tests/Bank.Domain.XunitV3.Tests.csproj"]
cd samples/Bank/csharp
dotnet mutate -f build/stryker/stryker-config.json
```

| Setting | How Stryker.NET reads it, and so mutate.net |
| --- | --- |
| `-f`, `--config-file` | From the current folder. |
| `test-projects` | Each a `.csproj`, or a folder with exactly one, from the current folder. Without it, the one project in the current folder is the test project. |
| `project` | A name, not a path: the project whose path contains it (`Bank.Domain.csproj`, `Bank.Domain`, `src/Bank.Domain/Bank.Domain.csproj`), among the projects the test projects reference. mutate.net also looks in the solution's projects and under the current folder, and the exact file name wins when several match. Without it, and with `test-projects` set, the project in the current folder is mutated. |
| `solution` | From the current folder. Without it, the one `.sln`/`.slnx` in the current folder. mutate.net uses it only to find `project`. When there is no project to find and the current folder has one solution, a run mutates every C# and F# project of it. |
| `mutate` | Not a path from anywhere: each glob is matched against the file's path relative to the project (or its full path). A rooted glob is made relative to the project. |

A `mutate.json` keeps its own rule: its paths are relative to the `mutate.json` file itself, wherever you run from.
Run output goes to `.mutate` in the current folder, as Stryker's `StrykerOutput` does.

## 3. Convert for good with `migrate`

```shell
dotnet mutate migrate                                        # stryker-config.json -> mutate.json, same folder
dotnet mutate migrate --source stryker-config.payments.json    # -> mutate.payments.json, same folder
dotnet mutate migrate --source stryker-config.payments.json --target ../mutate/payments.json
dotnet mutate migrate --source "stryker-config.*.json" --target ../mutate   # one file per focused config
```

| Option | Meaning |
| --- | --- |
| `-s`, `--source <file>` | A Stryker config. A folder means its `stryker-config.json`; `*` and `?` match several files (quote the pattern; it works in cmd and PowerShell too). Repeatable. Default: `stryker-config.json` in the current folder. |
| `--target <file or folder>` | A `.json` file for one source, or a folder (created if needed) for any number. Default: beside each source. |
| `--base-path <dir>` | The folder `dotnet stryker` ran in, which the Stryker config's paths are read from. Default: each source's own folder. |
| `--force` | Overwrite existing files. Without it, an existing file stops the migration. |

File names: `stryker-config.json` becomes `mutate.json`; `stryker-config.payments.json`, `stryker-payments.json` and
`payments.json` become `mutate.payments.json`. Paths inside are rewritten relative to the target's folder, so the
result works from there. The Stryker files are left as they are.

The Stryker file does not say which folder Stryker ran in, and its paths are relative to that folder. `migrate`
assumes it is the config's own folder, the usual setup (`stryker-config.json` beside the test project). If you ran
`dotnet stryker -f <path>` from somewhere else, say from the repository root, pass that folder with `--base-path`:

```shell
dotnet mutate migrate --source build/stryker/stryker-config.json --base-path .   # paths read from here
```

Without it, paths that cannot be found from the config's folder get a note that suggests `--base-path`. A run with
the Stryker config itself needs no option: it reads the paths from the current folder, as Stryker does, and prints
the `migrate` command that gives the same result.

Then run a converted config with `--config`:

```shell
dotnet mutate --config ../mutate/mutate.payments.json
```

## 4. How settings map

| Stryker.NET (`stryker-config`) | mutate.json | Notes |
| --- | --- | --- |
| `project` (or `project-file`) | `project` | A name, looked up as Stryker does (see "Where the config's paths are read from"), then written as a path. |
| `test-projects`, `test-project` | `testProjects` | From the base path. Without it, the one test project in the base path, as in Stryker. Always written as paths. |
| `solution` | (none) | Read from the base path to find `project`, then dropped. |
| `mutate` | `mutate` | Same glob syntax, relative to the project; `!` excludes. `{10..20}` spans, which count characters, become the lines they are on: `Money.cs:12-14`. |
| `ignore-mutations` | `excludeMutators` | Stryker mutator names map to mutate.net ids; see below. |
| `ignore-methods` | `ignoreMethods` | The same patterns, with the same meaning, also `--ignore-method` on the command line. |
| `mutation-level` | `mutationLevel` | Kept as is (`Basic`, `Standard`, `Advanced`, `Complete`), with the same meaning. See [mutator-profiles.md](mutator-profiles.md#mutation-levels-strykernet-style). |
| `reporters` | `reporters` | `html`, `markdown` kept; `json` becomes `json` and `stryker` (Stryker's `json` reporter writes the mutation-testing-report-schema file, which mutate.net's `stryker` reporter writes as `mutation-report.json`); `all` is all four; `progress`, `dots`, `cleartext`, `cleartexttree` dropped (mutate.net always prints a summary); any other, such as `dashboard`, dropped with a note. |
| `thresholds` (`high`, `low`, `break`) | `thresholds` | Same numbers and defaults (80, 60, 0). A score below `break` exits with code 3 (Stryker uses 1). `break` may be above `low`. |
| `break-at` | `thresholds.break` | Also `--break-at`/`-b` on the command line. |
| `concurrency` | `concurrency` | Test hosts at once. |
| `additional-timeout` | `timeoutMs` | Milliseconds added to every mutant's time limit. |
| `configuration` | `msBuildProperties.Configuration` | |
| `target-framework` | `msBuildProperties.TargetFramework` | |
| `since.target` (or `since: true`) | `since` | `since: true` means `master`, as in Stryker. `since.ignore-changes-in` is dropped. |
| `baseline` | `incremental` | `true`; see "What does not carry over yet". |
| `test-case-filter` | `testFilter` | The same `dotnet test --filter` syntax, also `--test-filter`/`--test-case-filter` on the command line. See below. |

`ignore-mutations` names, by enum or display name, any case:

| Stryker | mutate.net |
| --- | --- |
| `Arithmetic` | `arith.*` |
| `Equality` | `eq.*`, `rel.*`, `pattern.negate`, `pattern.remove-not` and the relational pattern swaps (`pattern.gt-to-ge`, ...) |
| `Boolean` | `bool.*` |
| `Logical` | `logic.*`, `pattern.or-to-and`, `pattern.and-to-or` |
| `Assignment` | `assign.*` |
| `Unary` | `unary.remove-negate`, `unary.plus-to-minus`, `unary.remove-bitwise-not` |
| `Update` | `unary.pre*`, `unary.post*` |
| `String` | the string literal mutators (`string.to-empty`, ...) and the `string.IsNullOrEmpty`/`IsNullOrWhiteSpace` ones |
| `StringMethod` | the string method swaps (`string.startswith-to-endswith`, ...) and `string.trim-to-empty`, `string.substring-to-empty`, `string.elementat-to-nul` |
| `Linq`, `linq.FirstOrDefault` | `linq.*`, or that method's mutators |
| `Bitwise` | `bit.*` |
| `Initializer` | `initializer.*` |
| `ArrayCreation` | `initializer.array-to-empty` |
| `CollectionExpression` | `initializer.collection-expression-to-empty`, `initializer.empty-collection-expression-to-default` |
| `NullCoalescing` | `null.*`, `assign.coalesce-to-plain` |
| `Math` | `math.*` |
| `Statement` | `statement.*` |
| `Block` | `block.*` |
| `Conditional` | `conditional.*` |
| `NegateConditional` | `conditional.negate` |
| `Checked` | `checked.remove` |
| `Regex` | `regex.*` |

`dotnet mutate list-mutators` lists every id.

### `test-case-filter`

Stryker hands the filter to VSTest; mutate.net evaluates it itself against the tests the test host
discovers, so it works the same on both test platforms and for every framework, and the coverage pass and every mutant run
only the selected tests. Supported: `FullyQualifiedName`, `Name`, `DisplayName`, `ClassName`, `Category` and
`TestCategory`, any trait name; `=`, `!=`, `~`, `!~`; `&`, `|`, parentheses; `\` escapes. Additions: `!( )`
negates a group, a value after `=` may hold `*` and `?`, and a filter may be a plain comma-separated list of names
or patterns (`"Bank.Application.Tests.Savings.*,Bank.Application.Tests.Payments.*"`). Comparisons ignore case, as in VSTest. A filter that
does not parse is kept in mutate.json with a note from `migrate`, and a run stops on it with exit code 2, as it
does when the filter matches no test.

```json
{ "testFilter": "Category!=Integration&FullyQualifiedName~Bank.Application.Tests.Savings" }
```

## 5. What does not carry over yet

These are dropped, each with a note:

- `disable-bail`, `disable-mix-mutants`, `break-on-initial-test-failure`: mutate.net always
  stops a mutant at its first failing test, tests one mutant at a time, and stops if the tests fail before mutation.
- `coverage-analysis`: per-test coverage is always on.
- The Stryker dashboard (`dashboard-url`, `project-info` and the `dashboard` reporter). mutate.net has its own, self-hosted
  dashboard: add the `dashboard` reporter to `mutate.json` and set `dashboard.baseUrl`, `dashboard.project` and
  `dashboard.version` (see [dashboard.md](dashboard.md)).
- `baseline` is mapped to `"incremental": true`: one portable `mutate-incremental.json` replaces the per-branch
  baseline report; keep it per branch with a CI cache or commit it (see [incremental.md](incremental.md)). Its
  `provider` settings are dropped.
- `language-version`, `msbuild-path`, `verbosity`, `log-to-file`: not needed. Use `--verbose` to see each step
  with timings.
- `solution`: not needed to mutate one project. To mutate every C# and F# project of a solution, as Stryker.NET does with
  `--solution` and no project, set `"solution"` in `mutate.json` or pass `--solution`.

## 6. Differences to expect

- Output goes to `.mutate` (`mutate-report.html`, `mutate-report.json`, and `mutation-report.json` with the
  `stryker` reporter) instead of `StrykerOutput`: in the folder you run from with a Stryker config, beside the file
  with a `mutate.json`.
- Mutant counts are counted differently. Stryker's "N mutants created" includes mutants it then drops: those that
  do not compile (`CompileError`) and block removals that repeat a statement removal (`Ignored`, "Removed by block
  already covered filter"). mutate.net does not create the duplicates, and compile errors
  do not count as mutants, so compare Stryker's Killed + Timeout + Survived + NoCoverage with mutate.net's mutants.
- **A timeout counts as killed only once it is confirmed.** Stryker counts every timeout as detected. mutate.net tests such a mutant again with higher limits: stopped
  again, it counts as killed; when every test passes then, it survived; without a clear answer it is unconfirmed and outside the score. See
  [loop-detection.md](loop-detection.md#the-second-look-killed-survived-or-unconfirmed). Check your `break` threshold when you move. The `stryker` reporter's format
  has no hit limit, so there it is written as a `Timeout` with the reason.
- Mutator sets differ a little: mutate.net also turns every `if` and loop condition into `true` and `false`,
  removes assignments, and mutates the patterns of static `Regex` calls (`Regex.IsMatch(s, "...")`) as well as
  `new Regex("...")`. Conditions that declare a pattern variable (`x is Foo f && f.Ok`) get no condition mutants in
  either tool, since `true` would read `f` unassigned.
- Results are cached in `.mutate/mutate-cache.json`; `--no-result-cache` runs every mutant again.
- Stryker's comments (`// Stryker disable once Equality : reason`, `// Stryker restore all`) are read, and cover the same code. A name that Stryker does not have
  gives a warning. mutate.net has [more ways](leaving-mutants-out.md) to leave mutants out.
- **Code marked `[ExcludeFromCodeCoverage]` is mutated.** Stryker leaves it out. That attribute says that coverage does not matter there, not that the code
  needs no test. For code that you want out of both, put `[ExcludeFromMutationCoverage]` from [MutateNet.Testing](leaving-mutants-out.md#the-attribute)
  beside it, or name the files or namespaces once for the project:

  ```csharp
  [assembly: ExcludeFromMutationCoverage(Scope = "namespaceanddescendants", Target = "~N:Bank.Infrastructure.Migrations", Reason = "Written by a tool.")]
  ```
