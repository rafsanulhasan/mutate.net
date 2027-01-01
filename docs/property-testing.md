# FsCheck and CsCheck tests (C#)

Property-based tests state a law (a deposit's rate never passes its cap, a reader gets back what the writer wrote) and check it against many
generated inputs. They need two things from a mutation testing tool that ordinary tests don't: inputs that are the
same in every run, or a mutant is killed today and survives tomorrow, and mutants that break the kind of law each test
states. mutate.net does both, with nothing to configure:

```text
CsCheck tests found: added the property.* mutators for algebra, equality, metamorphic, parallel, performance,
regression, specification, stateful (--exclude-mutator property.* turns them off).
```

mutate.net's own tests use CsCheck, for example
[SchedulingProperties.cs](../tests/Mutate.Core.Tests/Properties/SchedulingProperties.cs), and the F# versions of the two samples use FsCheck
([Calculator](../samples/Calculator/fsharp/Calculator.PropertyTests), [Bank](../samples/Bank/fsharp/tests/Bank.PropertyTests)). The kinds of tests
that none of them has are checked on `tests/fixtures/PropertyBased`, a small library in mutate.net's test suite.

## The same inputs in every run

FsCheck and CsCheck seed themselves from the clock, and neither has a setting that fixes this from outside (CsCheck's
`CsCheck_Seed` fixes only the first iteration). mutate.net rewrites the copy of `FsCheck.dll` or `CsCheck.dll` in its
sandbox so that every test starts from a fixed seed. Your build output and the NuGet cache are not touched.

- `--property-seed <n>` (`"propertySeed": 7`) picks another seed (default 0). A mutant that survives with one seed may
  be killed with another: that says the test needs more iterations, or a generator that reaches the case more often.
- `--property-seed random` (`"propertySeed": "random"`) leaves the inputs random, as in `dotnet test`.
- A seed that a test sets itself (FsCheck's `Replay`, CsCheck's `seed:`) still applies.
- CsCheck's samplers and `Faster` run on one thread, because which thread takes an iteration decides its input. The
  threads that `SampleParallel` runs operations on stay.
- The seed is part of each test's fingerprint, so changing it does not reuse cached verdicts of another seed.
- Checked with CsCheck 2.14, 3.2, 4.0 and 5.0 and FsCheck 2.16, 3.3 and 3.6, on xUnit v2 and v3, NUnit and MSTest. A
  version whose code mutate.net does not recognize keeps its random inputs, and the run says so.

## Mutators for each kind of test

The 17 `property.*` mutators change the code under test, never the tests or generators. No profile or mutation level
turns them on. The kinds of tests found in the test projects' sources do:

| Kind of test | Found by | Turns on |
| --- | --- | --- |
| Any FsCheck or CsCheck test | the library's name in the test project | `property.algebra.*` |
| Model-based, stateful | `SampleModelBased`, `SampleParallel`; FsCheck's `Machine`, `ICommandGenerator` | `property.stateful.*` |
| Metamorphic | `SampleMetamorphic`, or "metamorphic" in a test's name | `property.metamorphic.*` |
| Specification, state machine | `Spec.From`, `SampleModelBased`; FsCheck's `Machine`, `ICommandGenerator` | `property.specification.*` |
| Parallel, linearizability | `SampleParallel`, `SampleConcurrent`; `Parallel.For`, `Task.Run`, `new Thread` in an FsCheck or CsCheck project | `property.parallel.*` |
| Equality | `Equality`, `Equals(...)`, `GetHashCode`, `IEqualityComparer` | `property.equality.*` |
| Regression | `Check.Hash` | `property.regression.*` |
| Performance | `Faster`, `FasterAsync` | `property.performance.*` |

| Id | Change |
| --- | --- |
| `property.algebra.swap-arguments` | `f(a, b)` → `f(b, a)`, for two arguments of one type |
| `property.algebra.swap-operands` | `a - b` → `b - a` (also `/`, `%` and string `+`) |
| `property.algebra.reverse-compare` | `a.CompareTo(b)` → `b.CompareTo(a)` |
| `property.stateful.other-end` | add or remove at the other end of a list: `Add(x)` ↔ `Insert(0, x)`, `RemoveAt(0)` → `RemoveAt(Count - 1)`, `AddFirst` ↔ `AddLast` |
| `property.stateful.keep-first-value` | `d[key] = value` → `d.TryAdd(key, value)`: a second write to a key is lost |
| `property.metamorphic.swap-statements` | swaps two neighbouring statements that use the same state |
| `property.specification.wrong-state` | `State.A` → `State.B` where a state is assigned, returned or passed on (enums of the project, not `[Flags]`) |
| `property.parallel.remove-lock` | `lock (x) { ... }` → `{ ... }`, for a section that changes something |
| `property.parallel.interlocked-to-plain` | `Interlocked.Increment(ref x)`, `Add`, `Exchange`, ... → a plain read, then a write |
| `property.parallel.check-then-act` | `ConcurrentDictionary`'s `GetOrAdd`, `AddOrUpdate` and `TryAdd` → a lookup, then a write |
| `property.equality.identity-hash` | `GetHashCode` returns the object's identity hash, so equal values get different hash codes |
| `property.equality.reference-equals` | `Equals` compares references instead of values |
| `property.equality.ignore-member` | `Equals` ignores one of the members it compares |
| `property.regression.remove-rounding` | `Math.Round(x, n)` → `x` |
| `property.regression.midpoint-rounding` | `MidpointRounding.ToEven` ↔ `AwayFromZero` |
| `property.regression.single-precision` | a returned `double` is rounded to a `float` |
| `property.performance.slow-down` | a method with a loop takes ten times as long and does the same work |

- `--exclude-mutator property.*` (or `property.parallel.*`, ...) turns them off; `--include-mutator property.*` turns
  them on for any project. `--mutation-level Basic` does not get them unless they are included by name.
- `list-mutators` shows `tests` where other mutators show a profile and level.
- F# projects get fixed inputs too, but not these mutators.

### Parallel mutants do not depend on luck

Taking a lock away gives code that fails only when two threads meet within a few nanoseconds. The `property.parallel.*`
mutants hold that moment open until a second thread arrives (20 ms at most for the first 20 passes of a run, 0.2 ms
after that, and not at all after 2,000). Only a thread that updates the same dictionary or number counts, so another test that
runs beside it changes nothing. And a section whose lock is gone fails as soon as two threads are in it. So a
kill means that the tests do run the code on several threads at once, and a survivor that they don't. Other mutants in code with threads get
[a look with pauses](racing-tests.md).

## Reading the survivors

- **Metamorphic, parallel and algebraic tests compare the code with itself.** A change that is wrong in the same way
  on both sides survives: an emptied method still gives the same result in parallel as one call after the other. Add a test against a model or an expected value.
- **A performance test kills `slow-down` only for the method it calls the faster one.** The mutant of the slow side
  survives, as it should.
- **Most other mutants in timed code are not `Faster`'s business.** It stops when it is sure of the time, not after a
  number of inputs, so it can miss a wrong result that few inputs show, and not in the same way every time. Check
  results in an ordinary property next to it.

## Limits

- **A `Faster` test with a small margin can fail while coverage is recorded**, since both sides then carry the cost of
  mutant switches and the one with more of them slows more. The run stops and names the test: leave it out with
  `--test-filter "Name!~Performance"`, or widen its margin.
- **The time limit of a mutant** is 10 s plus 1.5 times its tests' time, instead of 5 s, when the tests use threads of
  their own or measure time: with a test host on every core they take several times as long as alone. `--timeout-ms`
  sets it. Endless loops still stop at the hit limit.
- **A mutant that loops forever in one test and fails another** can be `Killed` in one run and `HitLimit` or `Timeout` in the next,
  depending on which test came first. All three count as killed, so the score stays the same.
- **Detection reads text**, not the compiled tests: names in strings and comments (F# `(* *)` ones
  aside) don't count, and neither does a helper library that wraps FsCheck without naming it in the test project (use
  `--include-mutator`).
- CsCheck's causal profiling is a measuring tool, not a test, and gets no mutators.

## Cost

On `tests/fixtures/PropertyBased` (4 cores, medians of 5 runs), the 17 mutators add 28 mutants and 4 s to the CsCheck project (15.3 s
to 19.3 s), and 22 mutants and about 1 s to the FsCheck project (9.1 s to 9.9 s). Finding the tests reads the test
projects' sources once; rewriting a library happens once per test project. The numbers, next to Stryker.NET's, are in
[benchmarks.md](benchmarks.md#fscheck-and-cscheck-tests), and what fixed inputs change in
[performance.md](performance.md#fscheck-and-cscheck-tests).
