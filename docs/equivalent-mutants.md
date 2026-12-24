# Equivalent-mutant filters (C#)

An equivalent mutant changes the code without changing what it does: `x * 1` → `x / 1` gives `x` both ways, so no
test can kill it. Left in, it costs a test run and shows up as a survivor that lowers the score and that nobody can
fix. mutate.net's C# engine runs a set of filters over every mutant it makes in source code (not the `il.*` and
`arch.*` ones), after the placement guards and the type check, and drops the ones a filter proves
equivalent: they are not placed, not tested and not in the score, only counted.

## The filters

`dotnet mutate list-mutators` lists them after the mutators.

| Id | Drops | Why it is sound |
| --- | --- | --- |
| `equivalent.arithmetic-identity` | `x * 1` ↔ `x / 1` on integers, `float` and `double`; `x + 0` ↔ `x - 0` on integers | Both are exactly `x`: no overflow, no exception, no rounding. The constant must be on the right (`1 * x` → `1 / x` is a real change). |
| `equivalent.shift-by-zero` | `<<`, `>>`, `>>>` swapped when the count is a constant the width masks to 0 (`x << 0`, `i >> 32` on an `int`) | Every direction shifts by 0. |
| `equivalent.unreachable-boundary` | `<` ↔ `<=`, `>` ↔ `>=` against an integer constant the other operand's integer type cannot hold (`b < 300` on a `byte`, `u <= -1` on a `uint`) | The two differ only when both sides are equal, which cannot happen. |
| `equivalent.coalesce-null` | `a ?? null` → `a`, and → `null ?? a` | All three are `a`. |
| `equivalent.case-swap-no-letters` | `ToUpper` ↔ `ToLower` (and the `Invariant` pair) on a constant string of ASCII characters with no letters | No culture changes the case of ASCII digits, punctuation or spaces. Non-ASCII text is kept: some symbols (Ⓐ) have case. |
| `equivalent.trim-constant` | `Trim()` → `""` and `TrimStart()` ↔ `TrimEnd()` on a constant string, when both give the same text | Computed at mutation time. |
| `equivalent.single-element-linq` | `First` ↔ `Last`, `FirstOrDefault` ↔ `LastOrDefault`, `Min` ↔ `Max`, `MinBy` ↔ `MaxBy`, `OrderBy` ↔ `OrderByDescending`, `Order` ↔ `OrderDescending` on an array written with one element (`new[] { x }`) | One element: both pick it, and run the same delegates on it. |
| `equivalent.order-then-count` | `OrderBy` ↔ `OrderByDescending` (`Order` ↔ `OrderDescending`) directly followed by `Count()`, `LongCount()` or `Any()`, with no comparer and a built-in key type | The count does not depend on order; the key selector runs on the same elements in source order; comparing numbers, strings, enums or `DateTime` with the default comparer has no side effects. |
| `equivalent.round-integer` | `Math.Floor` ↔ `Math.Ceiling` (and `MathF`) of a value that holds an integer: an integer expression, cast or converted to `double`, `float` or `decimal` | Floor and ceiling of an integer are the integer. |
| `equivalent.redundant-jump` | removing `return;` or `yield break;` when the body ends right after it, or `continue;` when the loop body does, through blocks and `if`/`else` branches only (`if (x) { a(); continue; }` as the loop body's last statement) | Control reaches the same point either way. A `try`, `using`, `lock` or `switch` on the way keeps the mutant. |
| `equivalent.constant-value` | any mutant whose original is a constant and whose replacement, bound where the original stands, is a constant of the same type and the same value (`-0` → `0`, `1 < 2` → `1 <= 2`, a constant `true` condition → `true`) | The semantic model's constant folding: the value is the same bit for bit (`-0.0` and `0.0` differ, so do `1.0m` and `1.00m`). |

Precision matters more than coverage: a filter that drops a mutant a test could kill would hide a gap in the tests, so
each rule only fires when the original and the mutant compute the same value, with the same side effects and the
same exceptions, for every input. Cases that look equivalent but are not are kept on purpose:

- `x + 0` ↔ `x - 0` on `float` and `double`: `-0.0 + 0` is `+0.0` but `-0.0 - 0` is `-0.0`, and `ToString` shows `-0`.
- Anything on `decimal`: `1.50m / 1` is `1.5m`, which prints differently.
- `x * -1` ↔ `x / -1` on integers: `int.MinValue / -1` throws.
- `x * 0`, `0 * x`, `0 / x`: division by zero throws where multiplication does not.
- User-defined operators, whose meaning is unknown.
- `!!b` and `-(-x)`: the mutators remove one operator, which does change the value.
- `OrderBy(...).Sum()`: integer sums are checked, so the order decides whether one overflows, and floating-point sums
  round differently.
- `Count(predicate)` after an ordering: the predicate runs in a different order, which a side effect or an exception
  can show.
- `string.Empty` ↔ `""`: no mutator makes that change, so there is nothing to filter.

## Options

| Command line | mutate.json | Effect |
| --- | --- | --- |
| `--keep-equivalent` | `"keepEquivalent": true` | Turn every filter off: equivalent mutants are placed and tested as before. |
| `--disable-equivalent-filter <id>` (repeatable) | `"disableEquivalentFilters": ["equivalent.order-then-count"]` | Turn one filter off; `equivalent.*` turns them all off. |
| `--verbose` | | Print each filtered mutant: file, line, original → replacement, mutator and filter. |

## Reports

The console summary prints `N equivalent mutants filtered (by filter); --keep-equivalent keeps them` when there are
any. `mutate-report.json` has `equivalentFiltered` (the count over every project, 0 when none) and, per project,
`equivalentMutants`: each with `filePath`, `line`, `mutatorId`, `filterId`, `originalText` and `replacementText`. Filtered
mutants have no id and no status, so the score, the HTML and Markdown reports and the Stryker-schema report do not
show them; their keys are not part of the result cache, so turning the filters on or off keeps every other mutant's
cached verdict.

## Measured

`--no-test` runs on this repository (mutate.net 1.0.0-preview6 development build, 4-core Linux container):

| Project | Mutants | Filtered | Generate phase, filters on / off |
| --- | --- | --- | --- |
| src/Mutate.Core | 1,787 | 0 | 1.11 s / 1.17 s |
| src/Mutate.CSharp | 4,365 | 0 | 1.63 s / 1.79 s |
| src/Mutate.Cli | 3,010 | 0 | 1.62 s / 1.41 s |
| tests/fixtures/Calculator | 41 | 0 | 0.88 s / 0.97 s |

None of these projects holds a provably equivalent mutant, so nothing is filtered and no test time is saved; the
filters' cost is within the run-to-run noise of the generate phase. The candidates closest to equivalent in
Mutate.Core (`count > 0` → `count >= 0` on a count that is never negative, `continue;` statements that skip code that
follows) depend on facts the filters cannot prove from the code alone, and are kept. The filters pay off on code with
literal identities, out-of-range comparisons, constant conditions or one-element collections, which generated and
test-helper code tends to have more of.
