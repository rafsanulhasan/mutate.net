# Mutator profiles (C# and F#)

The default C# mutators are chosen so that most surviving mutants point at a real gap in the tests. Stronger
profiles add mutators that find more weak tests (boundary checks that only test one side, unchecked default
arguments, exception types nobody asserts on) at the cost of more mutants to run and more equivalent mutants (ones no
test could kill because the behavior did not change). They are opt-in.

| Profile | What runs |
| --- | --- |
| `default` | The standard mutators (`dotnet mutate list-mutators --mutator-profile default`). |
| `strong` | `default` plus every opt-in mutator below except the two noisiest constant ones. |
| `all` | `strong` plus `constant.increment` (`n` → `n + 1`) and `constant.negate` (`n` → `-n`). |

## Turning them on

```sh
dotnet mutate --mutator-profile strong
dotnet mutate --include-mutator return.* --include-mutator with.remove
dotnet mutate --mutator-profile all --exclude-mutator constant.*
```

```json
{
  "mutatorProfile": "strong",
  "includeMutators": ["constant.increment"],
  "excludeMutators": ["culture.*"]
}
```

- `--mutator-profile <default|strong|all>` (`"mutatorProfile"`) picks the profile. The command line wins over
  `mutate.json`.
- `--include-mutator <id or group.*>` (`"includeMutators"`, repeatable) turns on single opt-in ids or groups without
  the rest of their profile. Includes from `mutate.json` and the command line add up.
- `--exclude-mutator` (`"excludeMutators"`) always wins, whatever the profile or the includes say.
- [Comments, the attribute and `.editorconfig`](leaving-mutants-out.md) work for the new ids too. None of them turns on an id that the profile leaves out.
- `dotnet mutate list-mutators` prints each id with the profile that turns it on;
  `list-mutators --mutator-profile strong` prints only what that profile runs.
- A Stryker.NET config's `mutation-level` becomes `"mutationLevel"` (below).

The `property.*` mutators belong to no profile or level: FsCheck and CsCheck tests turn them on, or
`--include-mutator`. See [property-testing.md](property-testing.md). The same goes for `playwright.page.*` and
`playwright.server.*` and Playwright tests ([playwright.md](playwright.md)); `playwright.api.*` is in the default profile.

Profiles and levels apply to C# and F#. The JavaScript, Rust, Go and Python engines ignore them
(`list-mutators --language <name>` still prints a profile and a level for each of their ids).

## Mutation levels (Stryker.NET style)

`--mutation-level <Basic|Standard|Advanced|Complete>` (`"mutationLevel"`, case does not matter) picks mutators the
way Stryker.NET's `--mutation-level` does, instead of a profile. Each level runs the ones before it:

| Level | Runs |
| --- | --- |
| `Basic` | Arithmetic, equality, relational, logical and bitwise operators, patterns (`is`, relational and `and`/`or` patterns), block removal, `??`. |
| `Standard` | Adds assignments, booleans, unary operators, `checked`, conditionals, initializers, LINQ, statement removal, string literals and `string.IsNullOrEmpty`-style checks, and `ConfigureAwait`. |
| `Advanced` | Adds math, regex, string-method (`ToUpper`, `Trim`, `IndexOf`, ...) and collection-expression mutators, and every `strong` profile mutator. |
| `Complete` | Every mutator (the `all` profile). |

Each mutator kind sits at the level Stryker.NET 5.2 gives the matching Stryker mutator; mutators Stryker.NET has no
counterpart for sit at `Standard` (default-profile ones), `Advanced` (`strong`) or `Complete` (`all`). Without a
level, the profile decides, and the default profile runs everything up to `Standard` plus the math, regex,
string-method and collection-expression mutators. Note that Stryker.NET's own default is `Standard`, so
`--mutation-level Standard` runs fewer mutators than mutate.net's default.

- Giving both `--mutator-profile` and `--mutation-level` on the command line is a usage error. One on the command
  line wins over the other in `mutate.json`; with both in `mutate.json`, the level wins.
- `--include-mutator` and `--exclude-mutator` work with levels as with profiles.
- `list-mutators` prints each id's level after its profile; `list-mutators --mutation-level Basic` prints only what
  that level runs.
- `dotnet mutate migrate` and a Stryker config read on the fly keep `mutation-level` as `mutationLevel`.

## The opt-in mutators

| Id | Profile | Change |
| --- | --- | --- |
| `rel.lt-to-gt`, `rel.lt-to-eq`, `rel.lt-to-ne`, `rel.le-to-ge`, `rel.le-to-eq`, `rel.le-to-ne`, `rel.gt-to-lt`, `rel.gt-to-eq`, `rel.gt-to-ne`, `rel.ge-to-le`, `rel.ge-to-eq`, `rel.ge-to-ne` | strong | The rest of the relational matrix: each of `<` `<=` `>` `>=` becomes every other operator the default boundary swaps do not produce. |
| `eq.eq-to-lt`, `eq.eq-to-le`, `eq.eq-to-gt`, `eq.eq-to-ge`, `eq.ne-to-lt`, `eq.ne-to-le`, `eq.ne-to-gt`, `eq.ne-to-ge` | strong | `==` and `!=` become an ordering, where the operands have one (numbers, enums, types that define `<`). Never against `null` or `default`. |
| `constant.zero-to-one` | strong | `0` → `1`. |
| `constant.to-zero` | strong | `n` → `0`. |
| `constant.increment` | all | `n` → `n + 1` (skipped where it would overflow). |
| `constant.negate` | all | `n` → `-n` (not for unsigned literals, not under a unary minus). |
| `switch.remove-arm` | strong | Removes one arm of a switch expression, never the discard arm `_`: the value falls to the following arms. |
| `switch.remove-section` | strong | Removes one section of a switch statement, never the `default` section. Skipped when sections share a local, use `goto case`, or hold labels. |
| `with.remove` | strong | `x with { A = 1 }` → `x`. |
| `time.add-negate` | strong | `d.AddDays(n)` → `d.AddDays(-n)` (every `AddYears` ... `AddTicks`) on `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`. |
| `time.add-to-subtract`, `time.subtract-to-add` | strong | `Add(t)` ↔ `Subtract(t)` on those types and `TimeSpan` (`a.Subtract(b)` between two dates returns a `TimeSpan` and has no `Add` counterpart, so it is left alone). |
| `comparison.ignore-case` | strong | `StringComparison.Ordinal` → `OrdinalIgnoreCase`, `CurrentCulture` → `CurrentCultureIgnoreCase`, ...; also the `StringComparer` properties. |
| `comparison.match-case` | strong | The reverse: `OrdinalIgnoreCase` → `Ordinal`, ... |
| `comparison.culture-swap` | strong | `CurrentCulture` ↔ `InvariantCulture` (with or without `IgnoreCase`). |
| `culture.invariant-to-current`, `culture.current-to-invariant` | strong | `CultureInfo.InvariantCulture` ↔ `CultureInfo.CurrentCulture` (and `CurrentUICulture`), and the `NumberFormatInfo` and `DateTimeFormatInfo` `InvariantInfo` ↔ `CurrentInfo`. |
| `culture.remove-provider` | strong | Drops an `IFormatProvider` argument when an overload without it exists: `x.ToString("N2", c)` → `x.ToString("N2")`, `int.Parse(s, c)` → `int.Parse(s)`. |
| `argument.remove-optional` | strong | Drops an argument that binds to an optional parameter (the last positional one, or any named one), so the default applies. Only when the call still binds to the same method, never when the argument already equals the default, and never for caller-info or format-provider parameters. |
| `parallel.one-at-a-time` | strong | `Parallel.ForEach` and `Parallel.ForEachAsync` run with `MaxDegreeOfParallelism = 1`. See [parallel-tasks.md](parallel-tasks.md). |
| `return.default` | strong | The returned value → `default(T)` (0, `false`, `null`) for value types, nullable types and type parameters. |
| `return.empty-string` | strong | A returned string → `""`. |
| `return.empty-collection` | strong | A returned array, `IEnumerable<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>`, `ICollection<T>` or `IList<T>` → `Array.Empty<T>()`; a returned `List<T>`, `HashSet<T>`, `Dictionary<K, V>` (and other concrete `System.Collections.*` collections) → `new T()`. |
| `exception.to-base` | strong | `throw new ArgumentException(m)` → `throw new Exception(m)` (a leading string argument is kept as the message), in throw statements and throw expressions. Removing a throw is the default `statement.remove-throw`. |
| `arch.skip-layer`, `arch.peer-dependency`, `arch.dependent-dependency`, `arch.package-dependency`, `arch.drop-interface-prefix`, `arch.make-mutable`, `arch.remove-attribute` | strong | Break a design rule, for architecture tests only (six more `arch.*` run by default). See [architecture-tests.md](architecture-tests.md). |
| `blazor.remove-markup`, `blazor.remove-static-attribute`, `blazor.remove-key`, `blazor.remove-render-mode` | strong | Removes static text or elements, a plain HTML attribute, `@key` or `@rendermode` from a `.razor` file. See [blazor.md](blazor.md). |
| `razorpages.remove-text`, `razorpages.remove-static-attribute`, `razorpages.skip-encoding` | strong | Removes static text or a plain HTML attribute from a `.cshtml` file, or writes a value without encoding it. See [razor-pages.md](razor-pages.md). |
| `store.dispatch.twice` | strong | Sends a Fluxor action two times. See [stores.md](stores.md). |
| `rx.remove-scheduler` | strong | Leaves out `ObserveOn(s)`, `SubscribeOn(s)` and `Synchronize()` of a stream. See [reactive.md](reactive.md). |

F# has these mutators too, in its own syntax (`<>` for `!=`, a `match` arm, `{ x with A = 1 }`, `raise (XException m)`
and `invalidArg`). It lacks the `arch.*`, `blazor.*`, `razorpages.*`, `reactiveui.*` and `playwright.*` ones, `switch.remove-section` (F# has one `match`), and
`constant.zero-to-one` and `constant.to-zero`, which it has as `number.zero-to-one` and `number.to-zero` in the default
profile.
[mutators.md](mutators.md) lists both languages' mutators in full.

In C#, the return-value mutators cover `return x;` and expression bodies (`=> x`) of methods, local functions, properties,
indexers and operators, not lambdas. They skip literals (the literal mutators cover those), values that are already
empty or default, and values that assign something (`return TryGet(k, out v);`: the caller relies on `v`).

## Compiling

Every opt-in mutant but the `arch.*` ones (changed copies of the compiled assembly) is placed in the same mutant schemata as the default ones (`MutantControl.Is(id) ? mutant :
original`), and proposed only where the semantic model says it compiles: the replacement must bind to the same type
(and, for calls, to a real method; for `argument.remove-optional`, to the same method), literals that the compiler
converts as constants (`byte b = 5`, `mode == 0` on an enum) are left alone, and constant contexts (case labels,
attributes, default parameter values, `const`) are never mutated. A mutant that still does not compile is rolled back
on its own, like any other, and reported as a compile error.

## Cost

Measured on this repository (4 cores, shared with other builds, so the times are rough):

| Project | Profile | Mutants | Compile errors | Run |
| --- | --- | --- | --- | --- |
| `tests/fixtures/Calculator` (with tests) | default | 41 | 2 | 8.5 s |
| | strong | 79 | 2 | 8.2 s |
| | all | 87 | 2 | 9.0 s |
| `src/Mutate.Core` (`--no-test`) | default | 2075 | 11 | 16 s |
| | strong | 2939 | 11 | 19 s |
| | all | 3050 | 11 | 17 s |
| `src/Mutate.CSharp` (`--no-test`) | default | 4586 | 28 | 28 s |
| | all | 6160 | 28 | 25 s |
| `src/Mutate.Cli` (`--no-test`) | default | 3543 | 50 | 325 s |
| | all | 4764 | 50 | 277 s |

The compile errors are the same mutants in every profile (default mutators; the opt-in ones added none). Mutate.Cli's
time is dominated by rolling back those 50 default-profile errors, so it varies more than the mutant count. The strong
profile adds about 40% more mutants on library code (about twice as many on the small sample, which is mostly
comparisons and returns), so the mutant phase of a run grows by about that much; generating and compiling them adds
only a few seconds. Combine it with `--since`, `--incremental` or `--max-mutants` to keep CI runs short.

## Equivalent mutants to expect

- Culture swaps survive when the tests run under the invariant culture (CI images often do,
  `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`): pin a culture in the tests that care, or exclude `culture.*`.
- `comparison.ignore-case` survives where the compared strings never differ only by case.
- `constant.*` on loop bounds and buffer sizes is often equivalent or only changes performance.
- `return.default` on a value nobody reads.
