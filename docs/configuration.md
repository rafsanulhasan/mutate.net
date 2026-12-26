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

The [schema](../schema/mutate.schema.json) describes every setting, and the [README](../README.md#settings-files) shows an example with most of them.
