# Several projects and test projects in one run

One test project often tests several assemblies, and several test projects often test one. mutate.net runs them together: every project
is mutated, every test project runs once for all the projects it references, and there is one report and one score.

## On the command line

`--project` (`-p`) and `--test-project` (`-t`) can be repeated and take globs. A leading `!` excludes. Quote the globs, so that the shell
leaves them alone. The examples are for the [Bank sample](../samples/Bank/csharp) and run in its folder.

```shell
# Several projects; their test projects are found
dotnet mutate --project src/Bank.Domain --project src/Bank.Application

# One test project that tests several assemblies: mutate everything it references
dotnet mutate --project tests/Bank.Architecture.Tests

# Several test projects that test one assembly
dotnet mutate --project src/Bank.Application -t tests/Bank.Application.UnitTests -t tests/Bank.Application.IntegrationTests

# Globs
dotnet mutate --project "src/**/*.csproj" --project "!src/Bank.Api/**" --test-project "tests/**/*.csproj"

# Some projects of a solution
dotnet mutate --solution Bank.slnx --project src/Bank.Domain --project src/Bank.Application

# Several languages
dotnet mutate --solution Bank.slnx --project web/payments/package.json
```

## In mutate.json

```json
{
  "projects": ["src/**/*.csproj", "!src/Bank.Api/**", "web/payments/package.json"],
  "testProjects": ["tests/**/*.csproj"]
}
```

Paths start from the folder of the file. `"project"` still names a single project; with both, the run has all of them. A `--project` or
`--solution` on the command line replaces what the file names, and `--test-project` replaces `"testProjects"`. `dotnet mutate init
--project src/Bank.Domain --project web/payments` writes such a file.

Each language can also name its own, in its part of `mutate.json` or in `mutate.<language>.json`:

```json
{
  "languages": {
    "csharp": { "projects": ["src/Bank.Domain", "src/Bank.Application"], "testProjects": ["tests/**/*.csproj"] },
    "javascript": { "projects": ["web/payments", "web/lending"] }
  }
}
```

`dotnet mutate` then runs them all, and `dotnet mutate --language javascript` only the JavaScript ones. [Settings files](configuration.md)
says which settings a project gets.

## What a value can be

| Value | What it names |
| --- | --- |
| A project file | `.csproj`, `.fsproj`, `package.json`, `Cargo.toml`, `go.mod`, `pyproject.toml`, `pom.xml` and the others `--project` takes |
| A folder | The one project in it |
| A glob | Every project file it matches, and the project of every folder it matches. `bin`, `obj`, `node_modules`, `target`, `vendor`, `venv` and folders that start with a dot are skipped. Test projects among them are not mutated |
| A test project | The projects it references. Only that test project then runs for them, unless `--test-project` names others |
| A `.sln` or `.slnx` | The whole solution, or only the C# and F# projects that are named next to it |

## Which tests run for which project

A test project runs for the projects it references, directly or through another project. Without `--test-project`, mutate.net looks for the
test projects that reference each project, as it does for a single one. A test project you name that references none of the
projects is left out, and the run says so.

A project that no test project references is skipped, and the run says so too.

## C# and F#

All C# and F# projects are one run. Their test projects build together, a test project loads all the mutated assemblies
it references in one sandbox and runs its coverage pass once, and all test projects share one pool of test processes. Projects in different
folders may have the same name.

`--solution` mutates the F# projects of a solution as well as the C# ones since preview8.

## Other languages

Every other project is tested on its own, after the C# and F# ones, with its files in `.mutate/projects/<folder name>`. The report in `.mutate`
covers them all. These work over the whole run:

- **Score and exit code.** `--break-at` and `--fail-on-survivors` judge the score of all projects together. When a language has thresholds of its own
  in the settings, its part is judged by those as well.
- **Failures.** A project that does not build, or whose tests fail before mutation, is recorded in the report. The others still run, and the exit code is 1.
- **Budgets.** `--max-mutants` and `--time-budget` are for the whole run: each part gets what the ones before it left. A project that gets nothing
  is not run, and the run is incomplete (exit code 4).
- **Incremental file.** Each part has its own, such as `mutate-incremental.dotnet.json` and `mutate-incremental.web.json`.
- **File globs.** A glob that takes every file of one language (`**/*.cs`) does not leave out the files of the others.

`--wasm`, `--native` and `--llvm` still take one project.
