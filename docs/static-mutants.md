# Static mutants

A **static mutant** is a mutant in code that runs once per process, while the process starts or loads the code.
Per-test coverage cannot attribute it to a test (it ran for whichever test touched the code first, or before any
test), and a warm test host has already run it with no mutant active. So it needs every test, in a fresh process.
The idea and the option come from StrykerJS (`ignoreStatic`).

## What counts as static

The core marks a mutant static in two ways, so every language gets the same treatment:

1. **The language module finds it** (`Mutant.RunsOncePerProcess`):

   | Language | Static code |
   | --- | --- |
   | C# | static constructors, static field and property initializers, `[ModuleInitializer]` methods (source and IL mutation) |
   | F# | module-level values (`let limit = 10` in a module), `static let` and `static member val` |
   | Python | module-level (import-time) code, outside any function |
   | Go | package-level `var` initializers and `func init()`, outside function literals that run later (one called on the spot still counts) |
   | Java | `static` field initializers and `static { }` blocks |
   | C and C++ | (none: every run is a new process) |
   | PHP | code outside any function or method, which runs when its file is loaded |
   | JavaScript/TypeScript | the builder functions of Redux Toolkit (`createReducer`, `extraReducers`) since preview8; the rest is found by coverage, below |
   | Rust | (none: `static` items are constant; `LazyLock`/`OnceLock` closures are not flagged) |

   A lambda or local function inside static code runs on every call, so it is not static.

2. **The coverage pass finds it**: a mutant reached only outside any test (while the test host started, imported
   the test files or discovered the tests), and by no test. This is how JavaScript's top-level module code is found
   (`export const LIMIT = 2 * 50`), and it also catches Python import-time code and C# code that test discovery runs.

**Values filled on first use** (C# and F#): `s_table ??= Load();` or `if isNull table then table <- load ()` is not static, but a mutant that
keeps the value empty only shows in a process that has not filled it yet. Such a mutant runs the tests that reach it in a fresh process. It is not
marked static, and `--ignore-static` does not leave it out. In F# this covers `let mutable` values and `ref` cells of a module, `static let
mutable` and static properties, filled after an `if`, a `match` or in the function given to `defaultWith` or `orElseWith`.

The same goes for a static cache that is filled entry by entry: `TryGetValue`, `ContainsKey` or a similar check before `cache[key] = value` or
`cache.Add(...)`, `GetOrAdd` and `GetOrCreate`, `if (seen.Add(item))`, and a function that is returned together with its own cache (memoize). Code
that only runs when an entry is already there runs every test in a fresh process. Not found: a cache in an instance field, also when the object itself
is shared (a singleton), and one that is checked in one method and filled in another.

With `--il`, the same check is found in the compiled code, there for instance fields too: generated code often keeps them in an object that the whole process shares. System.Text.Json's
generator writes `Default.Customer` that way.

**Attributes** (C#). Libraries read an attribute once and keep what it said. So a mutant in a class that derives from `System.Attribute` runs its tests in a fresh process too. The
`@rendermode` of a Blazor component is one: Razor writes it as an attribute, and ASP.NET asks for it once per process.

**Assertions** (C#). Whether `Debug.Assert` or `Trace.Assert` fails a test is up to `Trace.Listeners`, one list for the whole process. Some tests clear it, and then no
assertion fails for the rest of that process. So a mutant in the condition of one runs the tests that reach it in a fresh process. Polly showed this: two such mutants were
killed in one run and survived the next.

**Results that tests share.** The same is true when a test keeps a result for the other tests, such as `static readonly Lazy<Result> s_result = new(() =>
Run(...))`. The code behind it runs in one test only, whichever comes first, so every mutant it reaches runs every test in a fresh process. In
mutate.net's own C# project one such field did that to 1,329 of 8,167 mutants. If the result is quick to make, let every test make its own.

**Java** finds values filled on first use by running the tests twice in one JVM. A mutant that a test reaches only the first time runs every test in a
fresh JVM. It is not marked static.

**Tasks left running** (C# and F#): `Task.WhenAll` → `Task.WhenAny` can leave tasks running after the test, so it gets a fresh process too, to keep
them away from the mutants after it. It is not marked static either.

A mutant reached both at load time and by tests (a "hybrid": a function called at the top level and by a test) is
not static, but still runs every test in a fresh process, since its load-time effect only shows there.

## How they are tested

Without `--ignore-static`, a static mutant that something reaches runs every test, and:

- **C# and F#**: a fresh test host (Microsoft.Testing.Platform or VSTest) started with the mutant already active, so the
  static initializer sees it. For a static field or property with an initializer, the coverage pass also records which tests read it
  (since preview8), and only those run. When that cannot be told, every test runs, as for static constructors.
- **Python**: a fresh `pytest` process instead of a warm worker.
- **Java**: a fresh JVM.
- **PHP**: a fresh PHP process.
- **JavaScript**: the warm Vitest or Jest process imports the test files and the code under test again for every run,
  so top-level code already sees the mutant. Mocha, Jasmine and Cucumber get a new worker process and Karma reloads
  its page. With Tap and the command runner every run is a new process; they cannot tell which mutants are static.
- **Go, Rust, C and C++**: every run is a fresh process of the test program anyway; in Go the mutant runs every test of the
  module.

In C# and F# runs, the tests that reach other mutants of the same file run first, since one of them most often notices the change. They run in
[stages](performance.md#the-tests-that-matter-first), all in the same process, and the run stops after the first stage with a failure.

**Which tests can reach code that fills a cache** (C# and F#). The coverage pass runs many tests in one process, so for such code
it only says which test came first. When enough mutants are in such code, each test therefore runs once more in a process of its own
before the mutants start, or each test class when that is too expensive, and a mutant then runs only the tests that reached it in one of the two. This may take at
most a tenth of the time that running every test against these mutants would take. The start of their processes does not count, because that time is not saved,
so in a project with quick tests (the Bank) every test runs against them. A test that fails alone counts for every mutant, and code that only runs
when an entry is already there still gets every test. With several test projects, each one decides for itself.

**Tests that depend on their order** (C# and F#). A test can expect static settings that another test changes. In
the project's own order it passes, in the order above it can fail, and that says nothing about the mutant. So a kill in
a fresh process counts only when its test passes there without the mutant, after the same tests. What a test passed
after is remembered, so one that kills many mutants is checked a few times, not once per mutant. Once a test fails that
way twice, only the likely killers still run first, and everything else runs in a second process in the project's own order.
Tests that were left out because they do not reach the mutant can matter there too: a test can kill it alone and pass after them.
So in such a project a kill by some of the tests counts only when the mutant is killed in the project's own order as well. For a likely killer
that is checked at its first, eighth and 64th kill, and when it fails, all its kills are judged again.
The same static settings can hide a mutant in a warm process, where an earlier test has already set them. So in such a
project every mutant that survived in a warm process runs once more in a fresh one, at the end of the run. So does every
mutant whose verdict is in doubt for another reason, such as a test process that ended before it was checked.
A test that fails only once does not change any of this, because it may only fail now and then, or when the machine is busy.

**What an earlier mutant left behind** (C# and F#). A mutant can leave a dirty object in a pool, and the next test that
takes it out fails, whatever mutant is active by then. So in a project with code that runs less often the second time,
such as a pool, a kill in a warm process counts only when the same test fails again with the same mutant, and then passes
without it. Otherwise the mutant gets a fresh process.

A static mutant that nothing reaches is `NoCoverage`, as any other.

## `--ignore-static`

`--ignore-static` (`"ignoreStatic": true` in mutate.json) does not test static mutants. A reached static mutant gets
status `Ignored` with reason `static mutant (--ignore-static)`, and so leaves the mutation score. It is still in the
report, marked static. This saves the fresh processes (a C# host start is around a second per mutant) at the cost of
not knowing whether the tests catch changes to initialization code.

## In the reports

- **mutate-report.json**: `"static": true` on the mutant (left out when false). `runsOncePerProcess` stays the
  language module's own finding.
- **mutation-report.json** (Stryker schema): the schema's `static` field.
- **HTML**: the mutant's detail line says `static (code that runs once per process)`, and the header has a line with
  the count.
- **Markdown**: a line with the count, and `(static)` after the mutator of a surviving static mutant.
- **Console summary**: `Static    N static mutants (code that runs once per process): N tested against every test,
  X s of test time` (the summed test time of those mutants; they run alongside the others), or `N ignored
  (--ignore-static)`.
