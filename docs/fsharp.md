# F# support

mutate.net mutates F# projects (`.fsproj`) with the same command, reports and warm Microsoft.Testing.Platform (MTP)
test hosts as C#:

```powershell
cd samples/Calculator/fsharp
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project Calculator
```

Point `--project` at the `.fsproj` (or its folder). Test projects are found as for C# (the test projects, `.csproj` or
`.fsproj`, that reference it) or given with `--test-project`; they run on MTP (xUnit v3, MSTest, NUnit or TUnit
with their MTP runner) or on VSTest. A C# test project over an F# library works too. Starting from the test project's folder
mutates the one project it references, as for C#.

In `mutate.json`, `"project"` names the `.fsproj` and `"mutate"` takes `.fs` globs (`dotnet mutate init` writes
`["**/*.fs"]` for an F# project); every other key works as for C#:

```json
{
  "project": "src/Bank.Application/Bank.Application.fsproj",
  "mutate": ["**/*.fs", "!Statements/**"],
  "testProjects": ["tests/Bank.Application.UnitTests/Bank.Application.UnitTests.fsproj"],
  "excludeMutators": ["string.*"]
}
```

## How it works

1. **Command line.** mutate.net asks MSBuild for the project's `fsc` command line with a design-time build
   (`ProvideCommandLineArgs`, `SkipCompilerExecution`), as IDEs do: options, references, defines and the source
   files in compile order. The project must build; when its output is missing it is built first.
2. **Mutants.** Each `.fs` file that the `--mutate` globs select is parsed with FSharp.Compiler.Service, with the
   project's defines and language version, and the project is type-checked once at the same time. The types say which
   function a name is and what it works on, so `List.length` becomes `List.sum` only on numbers and `+` on strings is
   left alone. Every mutant becomes a switch, which works anywhere because `if` is an expression in F#:

   ```fsharp
   let add a b = (if MutantControl.Is 1 then (a) - (b) else a + b)
   ```

   Mutants inside the original part nest, and several mutants of one expression chain with `elif`. Operands are
   parenthesized in the mutated branch, so precedence cannot change.
3. **Layout.** F# is indentation sensitive. A switch around one line is written on that line, and the start of every
   line keeps its column. A switch around several lines puts each branch on lines of its own and moves the original as
   a block, so its lines keep their places relative to each other. In a computation expression, statements such as
   `do!` and `yield` are switched without parentheses, as F# requires. A match arm is removed by a guard that is false
   while its mutant is active: `| 0 when not (MutantControl.Is 7) -> ...`. Each file is parsed again with its
   switches in place, and one that breaks the layout is left out.
4. **Runtime.** A small F# module, `MutateNet.Runtime.MutantControl`, is compiled first into the assembly. It reads
   the same control page as the C# runtime (`MUTATE_CONTROL_FILE`), so the MTP runner switches mutants in warm hosts,
   records per-test coverage and hit counts, and stops endless loops by the hit limit, exactly as for C#.
5. **Compile.** The copies are compiled with the project's own `fsc` and options into `<output>/fsharp/bin`
   (warnings are not errors there). A change that still does not type-check (units of measure that no longer match,
   for example) is found from the compiler's error positions, left out as a compile error, and the compile runs again.
6. **Tests.** The mutated assembly replaces the original in a copy of each test project's output, and the run goes
   on as for C#: a coverage pass, then each mutant against the tests that reach it.

Module values (`let limit = 10` at module level), `static let` and `static member val` run once per process; their
mutants run in a fresh test host, as C# static initializers do.

## Mutators

F# has 284 mutators: every C# mutator whose syntax exists in F#, seven for Fluxor and Elmish ([stores.md](stores.md)) and 49 for reactive libraries ([reactive.md](reactive.md)) included, under the same id (but for numbers, `number.*`, and list and array literals, `collection.*`), so `--exclude-mutator` and
`mutate.json` entries work for both. [mutators.md](mutators.md#f) lists them all, with the C# ones F# has no use for
and why. `dotnet mutate list-mutators --language fsharp` prints them too.

| Group | Changes |
| --- | --- |
| Operators | `+` ↔ `-`, `*` ↔ `/`, `%` → `*`, `<` `<=` `>` `>=` `=` `<>`, `&&` ↔ `\|\|`, `not x` → `x`, `&&&` `\|\|\|` `^^^` `<<<` `>>>` `~~~`, `-x` → `x`, `Checked.(+)` → `(+)` |
| Conditions | an `if`, `elif` or `while` condition → `true`, `false` or its opposite (a `when` guard gets only the changes inside it); `x :? T` → `not (x :? T)`; `P \| Q` ↔ `P & Q` |
| Statements and blocks | removes an assignment (`<-`), a call that returns unit, a call piped to `ignore`, `do!`, `yield`, a `raise`, `failwith` or `invalidArg` in statement position, and whole bodies of functions, `if`, loops and computation expressions |
| Collections and LINQ | the `List`, `Seq`, `Array` and `Set` functions and the LINQ methods with the same meaning: `List.head` ↔ `List.last`, `Seq.exists` ↔ `Seq.forall`, `Array.sortBy` ↔ `Array.sortByDescending`, `List.sum` → `List.max`, `xs.First()` ↔ `xs.Last()`, ...; `[ a; b ]` → `[]` and `[\| a \|]` → `[\|\|]` and back |
| Options | `defaultArg a b` and `Option.defaultValue b a` → the value or the default alone |
| Literals and strings | `true` ↔ `false`, `"text"` ↔ `""`, `$"..."` → `""`, a number → `0` and `0` → `1` in its own type, `ToUpper` ↔ `ToLower`, `Trim()` → `""`, `String.IsNullOrEmpty` checks, ... |
| Math and regex | `floor` ↔ `ceil`, `min` ↔ `max`, `sin` → `cos`, ... and their `Math` and `MathF` methods; the patterns of `Regex` calls (the same engine as C#) |
| Async | `ConfigureAwait(false)` and `ConfigureAwait(true)` on tasks and value tasks, on by default, as for C# ([how to kill them](configure-await.md)) |
| Parallel tasks | `Task.WhenAll` ↔ `Task.WhenAny`; `Parallel.ForEach` and `Parallel.ForEachAsync` over the first item only, with their exceptions lost (`ForEachAsync`), or one item at a time (strong profile); [how to kill them](parallel-tasks.md) |
| Strong profile | the rest of the relational matrix, match arms removed, `{ x with A = 1 }` → `x`, returned values → a default, dates, cultures, `StringComparison`, optional arguments, exception types |

Profiles and levels (`--mutator-profile`, `--mutation-level`) work as for C#; see
[mutator-profiles.md](mutator-profiles.md).

Pipelines and composition (`|>`, `>>`, `@`) are never changed; the functions and expressions inside them are.

Left alone: `inline` functions (their code is copied into the callers, test assemblies included, so their mutants
could never be seen by the tests), `[<Literal>]` values, format strings of `printf`, `sprintf`, `failwithf` and the
rest, quotations (`<@ ... @>`), `query { ... }` and lambdas that become expression trees, statements and whole bodies in computation expressions
other than `task`, `async`, `backgroundTask`, `seq`, lists and arrays (the expressions inside them are mutated), named arguments
(`f(name = value)`), index expressions (`xs[0]`), units-of-measure literals, and expressions that hold a string over
several lines where moving them would change the string.

## Known gaps

- **Release builds.** With optimizations on, the F# compiler can inline small functions of the library into the
  test assembly, so mutants there are never seen. mutate.net warns when the project compiles with `--optimize+`;
  mutate a Debug build (the default).
- **Projects that do not type-check** in FSharp.Compiler.Service (a type provider that cannot load, for example)
  get a warning and only the changes that need no types.
- **Equivalent-mutant filters** ([equivalent-mutants.md](equivalent-mutants.md)) are C# only, and
  `// mutate-disable-next-line` comments are not read in F# files.
- **Signature files** (`.fsi`) are compiled as they are; their implementation files are mutated.
- **Test fingerprints** for the result cache and the incremental file: an F# test file is fingerprinted as a
  whole, so any edit to it re-tests every mutant its tests cover (C# tests are fingerprinted per class). C# test
  projects over an F# library are fingerprinted as usual.
- **FsCheck tests** get the same generated inputs in every run, but the `property.*` mutators are C# only
  ([property-testing.md](property-testing.md)).
- `--il` (IL mutation) is C# only. `--test-filter` works, since F# tests run on the same runners as C# tests.
