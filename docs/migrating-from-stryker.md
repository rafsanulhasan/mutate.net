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
| `reporters` | `reporters` | `html`, `json`, `markdown` kept; `all` is all three; `progress`, `dots`, `cleartext`, `cleartexttree` dropped (mutate.net always prints a summary). |
| `concurrency` | `concurrency` | Test hosts at once. |
| `additional-timeout` | `timeoutMs` | Milliseconds added to every mutant's time limit. |
| `configuration` | `msBuildProperties.Configuration` | |
| `target-framework` | `msBuildProperties.TargetFramework` | |
| `since.target` (or `since: true`) | `since` | `since: true` means `master`, as in Stryker. |

`ignore-mutations` names, by enum or display name, any case:

| Stryker | mutate.net |
| --- | --- |
| `Arithmetic` | `arith.*` |
| `Equality` | `eq.*`, `rel.*` |
| `Boolean` | `bool.*` |
| `Logical` | `logic.*`, `pattern.*` |
| `Assignment` | `assign.*` |
| `Unary` | `unary.remove-negate`, `unary.remove-bitwise-not` |
| `Update` | `unary.pre*`, `unary.post*` |
| `String` | the string literal mutators (`string.to-empty`, ...) |
| `StringMethod` | the string method swaps (`string.startswith-to-endswith`, ...) |
| `Linq`, `linq.FirstOrDefault` | `linq.*`, or that method's mutators |
| `Bitwise` | `bit.*` |
| `Initializer`, `ArrayCreation` | `initializer.*` |
| `CollectionExpression` | `initializer.collection-to-empty` |
| `NullCoalescing` | `null.*`, `assign.coalesce-to-plain` |
| `Math` | `math.*` |
| `Statement` | `statement.*` |
| `Block` | `block.*` |
| `Conditional` | `conditional.*` |
| `Checked`, `Regex` | none yet (dropped with a note) |

`dotnet mutate list-mutators` lists every id.

## 5. What does not carry over yet

These are dropped, each with a note:

- `thresholds` and `break-at`: no exit code for a low score yet. Check the score in CI from `mutate-report.json`.
- `ignore-methods`: use `excludeMutators`, or a `// mutate-disable-next-line <ids> -- reason` comment.
- `mutation-level`: mutate.net runs every mutator that is not excluded.
- `test-case-filter`, `disable-bail`, `disable-mix-mutants`, `break-on-initial-test-failure`: mutate.net always
  stops a mutant at its first failing test, tests one mutant at a time, and stops if the tests fail before mutation.
- `coverage-analysis`: per-test coverage is always on.
- `baseline` and the dashboard (`dashboard-url`, `project-info`): use the result cache (on by default) and `since`.
- `solution`, `language-version`, `msbuild-path`, `verbosity`, `log-to-file`: not needed. Use `--verbose` to see
  each step with timings.

## 6. Differences to expect

- Output goes to `.mutate` (`mutate-report.html`, `mutate-report.json`) instead of `StrykerOutput`.
- Mutator sets differ, so the counts differ a little: mutate.net usually generates at least as many mutants.
- Results are cached in `.mutate/mutate-cache.json`; `--no-result-cache` runs every mutant again.
- A Stryker inline comment (`// Stryker disable ...`) is not read; use `// mutate-disable-next-line`.
