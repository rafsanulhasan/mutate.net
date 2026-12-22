# F# support

mutate.net mutates F# projects (`.fsproj`) with the same command, reports and warm Microsoft.Testing.Platform (MTP)
test hosts as C#:

```powershell
cd samples/fsharp-calculator
dotnet run --project ../../src/Mutate.Tool -f net11.0 -- run --project Calculator
```

Point `--project` at the `.fsproj` (or its folder). Test projects are found as for C# (the projects, `.csproj` or
`.fsproj`, that reference it) or given with `--test-project`; they run on MTP (xUnit v3, MSTest, NUnit or TUnit
with their MTP runner) or on VSTest. A C# test project over an F# library works too. Starting from the test project's folder
mutates the one project it references, as for C#.

In `mutate.json`, `"project"` names the `.fsproj` and `"mutate"` takes `.fs` globs (`dotnet mutate init` writes
`["**/*.fs"]` for an F# project); every other key works as for C#:

```json
{
  "project": "src/Orders/Orders.fsproj",
  "mutate": ["**/*.fs", "!Generated/**"],
  "testProjects": ["tests/Orders.Tests/Orders.Tests.fsproj"],
  "excludeMutators": ["string.*"]
}
```

## How it works

1. **Command line.** mutate.net asks MSBuild for the project's `fsc` command line with a design-time build
   (`ProvideCommandLineArgs`, `SkipCompilerExecution`), as IDEs do: options, references, defines and the source
   files in compile order. The project must build; when its output is missing it is built first.
2. **Mutants.** Each `.fs` file that the `--mutate` globs select is parsed with FSharp.Compiler.Service (untyped
   syntax tree, the project's defines and language version). Every mutant becomes a switch, which works anywhere
   because `if` is an expression in F#:

   ```fsharp
   let add a b = (if MutantControl.Is 1 then (a) - (b) else a + b)
   ```

   Mutants inside the original part nest, and several mutants of one expression chain with `elif`. Operands are
   parenthesized in the mutated branch, so precedence cannot change.
3. **Layout.** F# is indentation sensitive, so only expressions that sit on one line are mutated: the switch is
   written on that same line, and the start of every line keeps its column, so the offside rule sees the same
   layout.
4. **Runtime.** A small F# module, `MutateNet.Runtime.MutantControl`, is compiled first into the assembly. It reads
   the same control page as the C# runtime (`MUTATE_CONTROL_FILE`), so the MTP runner switches mutants in warm hosts,
   records per-test coverage and hit counts, and stops endless loops by the hit limit, exactly as for C#.
5. **Compile.** The copies are compiled with the project's own `fsc` and options into `<output>/fsharp/bin`
   (warnings are not errors there). Some changes do not type-check (`-` on strings, units of measure that no longer
   match); the compiler's error positions name the mutant, which is left out as a compile error, and the compile
   runs again.
6. **Tests.** The mutated assembly replaces the original in a copy of each test project's output, and the run goes
   on as for C#: a coverage pass, then each mutant against the tests that reach it.

Module values (`let limit = 10` at module level), `static let` and `static member val` run once per process; their
mutants run in a fresh test host, as C# static initializers do.

## Mutators

`dotnet mutate list-mutators --language fsharp` lists them; `--exclude-mutator` takes ids and groups (`rel.*`).

| Group | Changes |
| --- | --- |
| Arithmetic | `+` ↔ `-` (not where an operand is a string literal or `string x`), `*` ↔ `/`, `%` → `*` |
| Relational and equality | `<` → `<=` and `>=`, `>` → `>=` and `<=`, `<=` → `<` and `>`, `>=` → `>` and `<`, `=` ↔ `<>` |
| Logical and bitwise | `&&` ↔ `\|\|`, `not x` → `x`, `&&&` ↔ `\|\|\|` |
| Unary | `-x` → `x` |
| Conditional | `if c then` → `if not (c) then` (also `elif`) |
| Literals | `true` ↔ `false`, `"text"` → `""`, `""` → `"mutate.net"`, a number → `0` and `0` → `1` in its own type (`0L`, `0.0`, `0M`, `0uy`, ...) |
| Collections | `[ a; b ]` → `[]`, `[\| a; b \|]` → `[\|\|]` (list and array expressions and comprehensions) |

Pipelines and composition (`|>`, `>>`, `@`) are never changed; the expressions inside them are.

Left alone: `inline` functions (their code is copied into the callers, test assemblies included, so their mutants
could never be seen by the tests), `[<Literal>]` values, format strings of `printf`, `sprintf`, `failwithf` and the
rest, interpolated strings, quotations (`<@ ... @>`), named arguments (`f(name = value)`), index expressions
(`xs[0]`), units-of-measure literals, and expressions that span several lines.

## Known gaps

- **Release builds.** With optimizations on, the F# compiler can inline small functions of the library into the
  test assembly, so mutants there are never seen. mutate.net warns when the project compiles with `--optimize+`;
  mutate a Debug build (the default).
- **Multi-line expressions** are not mutated (a multi-line `if` condition, a pipeline split over lines is mutated
  only inside each line).
- **No type information.** Mutants are found on the untyped tree; those that do not type-check cost one extra
  `fsc` run per round (rounds stop after 12). A project with many string `+` on variables pays a second compile.
- **Solutions.** `--solution` mutates C# projects only; run F# projects one at a time with `--project`.
- **Signature files** (`.fsi`) are compiled as they are; their implementation files are mutated.
- **Test fingerprints** for the result cache and the incremental file: an F# test file is fingerprinted as a
  whole, so any edit to it re-tests every mutant its tests cover (C# tests are fingerprinted per class). C# test
  projects over an F# library are fingerprinted as usual.
- `--il` (IL mutation) is C# only. `--test-filter` works, since F# tests run on the same MTP runner.
- Not yet mutated: `match` arms and guards beyond their expressions, `while` conditions, statement removal
  (`do`/unit expressions), string methods, `Option`/`Result` functions, computation-expression keywords.
