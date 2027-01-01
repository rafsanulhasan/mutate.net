# What stays the same

From Preview 9 on, what other tools and your own files depend on is frozen. A script, a `mutate.json` or a dashboard that works with Preview 9 keeps
working with every later preview and with 1.x.

| Frozen | Listed in | What it means |
| --- | --- | --- |
| [The score](#the-score) | below | The same outcomes give the same score |
| The command line | [frozen/command-line.txt](frozen/command-line.txt) | Commands, options and exit codes keep their names and meanings |
| The settings | [frozen/settings.txt](frozen/settings.txt) | Every setting of `mutate.json`, `mutate.toon` and the files per language, with its type |
| The report format | [frozen/report.txt](frozen/report.txt) | Every property of `mutate-report.json` (schema version 1), with its type |
| The names of the mutators | [frozen/mutators.txt](frozen/mutators.txt) | The names you use in comments, `.editorconfig`, `--exclude-mutator` and settings |

A test compares each list with the code, so a change cannot happen by accident.

Until 1.0 only a bug can change something here, and the changelog then says so. After 1.0, new options, settings, report properties and mutators can be added in
a minor version. Taking one away, giving it another meaning, or changing the score needs a new major version.

**Not frozen:** the text on the console (use `--format json` in scripts), the look of the HTML, Markdown and PDF reports, how long a run takes, the files of the
result cache, and defaults that only decide speed, such as the number of processes. A new version may also correct a wrong verdict, which can move a score.

## The score

```text
score = (killed + timeout + hit limit) / (killed + timeout + hit limit + survived + no coverage)
```

- A timeout or a hit limit counts only when [a second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) confirmed it.
- Unconfirmed stops, compile errors, runtime errors and ignored mutants are shown on their own and are not in the score.
- The score of the covered code leaves out "no coverage".
- Reports say which rule they follow: `scoringRule` is 2 for this one. In reports from before Preview 9 it is 1 or missing.

### What changed since Preview 7

| Version | Change | What it does to a score |
| --- | --- | --- |
| Preview 8 | A `ConfigureAwait` mutant is killed only by a test that [checks the context](configure-await.md) | Lower where a project has many such calls: 80.8% instead of 86.4% on the Bank's `Bank.Application` |
| Preview 8 | New mutators, such as Playwright, Rx, stores, Razor Pages and parallel tasks | Up or down, only in projects that use these |
| Preview 9 | Confirmed timeouts and hit limits count as killed; up to Preview 8 they were left out | The same or a little higher |
| Preview 9 | A mutant that only made a loop longer, and passes its tests, is reported as survived | A little lower where it happens |
| Preview 9 | C# and F#: a kill by a test that fails in the same order without the mutant no longer counts, in projects whose tests share static state | A little lower there |
| Preview 9 | C#: mutants for texts in patterns and for LINQ on `ImmutableArray`. PHP: 45 more kinds of mutants | Up or down |
| Preview 9 | C# and F#: a survivor in code with threads is tested once more [with pauses](racing-tests.md), and a `property.parallel.*` mutant waits only for a thread that updates the same thing | The same or a little higher, and the same in every run |

Check your `--break-at` once after the update. Older reports keep their score, and the dashboard marks where the rule changed.

## Support for each language

- **Supported:** a bug is fixed before the next release, and everything above holds.
- **Experimental:** it works on the samples and its own tests, but few real projects have been tried. Its mutators can still change before 1.0, and the changelog says so.

| Language | Level | Test frameworks |
| --- | --- | --- |
| C# | Supported | xUnit v2 and v3, NUnit, MSTest, TUnit, on Microsoft.Testing.Platform and VSTest |
| F# | Supported | the same |
| JavaScript, TypeScript | Supported | Vitest, Jest, Mocha, Jasmine, Karma, Cucumber, Tap, any command |
| Rust | Supported | `cargo test` |
| Go | Supported | `go test` |
| Python | Supported | pytest |
| Java | Experimental | JUnit and TestNG, with Maven or Gradle |
| C, C++ | Experimental | the programs that CTest runs |
| PHP | Experimental | PHPUnit |
| Assembly | Experimental | the programs that CTest runs |
| Compiled code: `--wasm`, `--native`, `--llvm`, `--bytecode` | Experimental | see [wasm.md](wasm.md), [native.md](native.md), [llvm.md](llvm.md) and [java.md](java.md) |

All of them are tested on Linux. Nothing has been run on a Mac.

On Windows 11 (x64):

| Language | What ran there |
| --- | --- |
| C#, F# | the samples, every test framework, the tests of mutate.net itself, and [real projects](real-projects.md) |
| JavaScript, TypeScript | the samples, with every runner |
| Rust, Go, Python | the samples |
| C, C++ | the Calculator samples, with Visual C++ |
| `--wasm`, `--native` | the samples in [wasm.md](wasm.md) and [native.md](native.md) |
| Java, `--bytecode`, PHP, assembly | nothing yet |
| `--llvm` | not supported on Windows: the run stops and says so |
