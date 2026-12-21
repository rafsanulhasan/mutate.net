# Migrating from Stryker.NET

mutate.net can run your Stryker.NET setup as it is, and it can convert it to its own `mutate.json` files. This guide
covers both, how each Stryker setting maps, and what does not carry over yet.

## 1. Install

```shell
dotnet tool install --global dotnet-mutate --prerelease
```

Test projects must run on Microsoft.Testing.Platform (xUnit v3, MSTest, NUnit or TUnit on MTP), as with
`dotnet stryker --test-runner mtp`.

## 2. Run with your Stryker config as it is

Run `dotnet mutate` where you ran `dotnet stryker`, usually the test project's folder:

```shell
cd tests/MyLib.Tests
dotnet mutate
```

- With no `mutate.json` there, `stryker-config.json` is read and converted in memory for that run. No file is
  written and the Stryker file is not changed. The run prints the conversion and every setting it dropped.
- In a folder whose only project is a test project, mutate.net mutates the project that test project references,
  as Stryker does.
- A focused config is passed with `-f` or `--config-file`, as with Stryker, or with `-c` / `--config`:

```shell
dotnet mutate -f stryker-config.orders.json
```

A file counts as a Stryker config when its name starts with `stryker` or it has a top-level `"stryker-config"`
object, so focused configs with any name work.

## 3. Convert for good with `migrate`

```shell
dotnet mutate migrate                                        # stryker-config.json -> mutate.json, same folder
dotnet mutate migrate --source stryker-config.orders.json    # -> mutate.orders.json, same folder
dotnet mutate migrate --source stryker-config.orders.json --target ../mutate/orders.json
dotnet mutate migrate --source "stryker-config.*.json" --target ../mutate   # one file per focused config
```

| Option | Meaning |
| --- | --- |
| `-s`, `--source <file>` | A Stryker config. A folder means its `stryker-config.json`; `*` and `?` match several files (quote the pattern; it works in cmd and PowerShell too). Repeatable. Default: `stryker-config.json` in the current folder. |
| `--target <file or folder>` | A `.json` file for one source, or a folder (created if needed) for any number. Default: beside each source. |
| `--force` | Overwrite existing files. Without it, an existing file stops the migration. |

File names: `stryker-config.json` becomes `mutate.json`; `stryker-config.orders.json`, `stryker-orders.json` and
`orders.json` become `mutate.orders.json`. Paths inside are rewritten relative to the target's folder, so the
result works from there. The Stryker files are left as they are.

Then run a converted config with `--config`:

```shell
dotnet mutate --config ../mutate/mutate.orders.json
```

## 4. How settings map

| Stryker.NET (`stryker-config`) | mutate.json | Notes |
| --- | --- | --- |
| `project` | `project` | Looked up among the test projects' references by name, then written as a path. |
| `test-projects`, `test-project` | `testProjects` | Without it, the one `.csproj` in the config's folder, as in Stryker. |
| `mutate` | `mutate` | Same glob syntax, relative to the project; `!` excludes. `{10..20}` line spans are dropped (the whole file is mutated). |
| `ignore-mutations` | `excludeMutators` | Stryker mutator names map to mutate.net ids; see below. |
| `reporters` | `reporters` | `html`, `markdown` kept; `json` becomes `json` and `stryker` (Stryker's `json` reporter writes the mutation-testing-report-schema file, which mutate.net's `stryker` reporter writes as `mutation-report.json`); `all` is all four; `progress`, `dots`, `cleartext`, `cleartexttree` dropped (mutate.net always prints a summary). |
| `thresholds` (`high`, `low`, `break`) | `thresholds` | Same numbers and defaults (80, 60, 0). A score below `break` exits with code 3 (Stryker uses 1). `break` may be above `low`. |
| `break-at` | `thresholds.break` | Also `--break-at`/`-b` on the command line. |
| `concurrency` | `concurrency` | Test hosts at once. |
| `additional-timeout` | `timeoutMs` | Milliseconds added to every mutant's time limit. |
| `configuration` | `msBuildProperties.Configuration` | |
| `target-framework` | `msBuildProperties.TargetFramework` | |
| `since.target` (or `since: true`) | `since` | `since: true` means `master`, as in Stryker. |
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
| `Checked` | `checked.remove` |
| `Regex` | `regex.*` |

`dotnet mutate list-mutators` lists every id.

### `test-case-filter`

Stryker hands the filter to VSTest; mutate.net evaluates it itself against the tests Microsoft.Testing.Platform
discovers, so it works the same for xUnit v3, MSTest, NUnit and TUnit, and the coverage pass and every mutant run
only the selected tests. Supported: `FullyQualifiedName`, `Name`, `DisplayName`, `ClassName`, `Category` and
`TestCategory`, any trait name; `=`, `!=`, `~`, `!~`; `&`, `|`, parentheses; `\` escapes. Additions: `!( )`
negates a group, a value after `=` may hold `*` and `?`, and a filter may be a plain comma-separated list of names
or patterns (`"MyApp.Tests.Orders.*,MyApp.Tests.Billing.*"`). Comparisons ignore case, as in VSTest. A filter that
does not parse is kept in mutate.json with a note from `migrate`, and a run stops on it with exit code 2, as it
does when the filter matches no test.

```json
{ "testFilter": "Category!=Integration&FullyQualifiedName~MyApp.Tests.Orders" }
```

## 5. What does not carry over yet

These are dropped, each with a note:

- `ignore-methods`: use `excludeMutators`, or a `// mutate-disable-next-line <ids> -- reason` comment.
- `mutation-level`: mutate.net runs every mutator that is not excluded.
- `disable-bail`, `disable-mix-mutants`, `break-on-initial-test-failure`: mutate.net always
  stops a mutant at its first failing test, tests one mutant at a time, and stops if the tests fail before mutation.
- `coverage-analysis`: per-test coverage is always on.
- `baseline` and the dashboard (`dashboard-url`, `project-info`): use the result cache (on by default) and `since`.
- `solution`, `language-version`, `msbuild-path`, `verbosity`, `log-to-file`: not needed. Use `--verbose` to see
  each step with timings.

## 6. Differences to expect

- Output goes to `.mutate` (`mutate-report.html`, `mutate-report.json`, and `mutation-report.json` with the
  `stryker` reporter) instead of `StrykerOutput`.
- Mutant counts are counted differently. Stryker's "N mutants created" includes mutants it then drops: those that
  do not compile (`CompileError`) and block removals that repeat a statement removal (`Ignored`, "Removed by block
  already covered filter"). mutate.net does not create the duplicates and reports compile errors apart, so compare
  Stryker's Killed + Survived + Timeout + NoCoverage with mutate.net's mutants minus compile errors.
- Mutator sets differ a little: mutate.net also turns every `if` and loop condition into `true` and `false`,
  removes assignments, and mutates the patterns of static `Regex` calls (`Regex.IsMatch(s, "...")`) as well as
  `new Regex("...")`. Conditions that declare a pattern variable (`x is Foo f && f.Ok`) get no condition mutants in
  either tool, since `true` would read `f` unassigned.
- Results are cached in `.mutate/mutate-cache.json`; `--no-result-cache` runs every mutant again.
- A Stryker inline comment (`// Stryker disable ...`) is not read; use `// mutate-disable-next-line`.
