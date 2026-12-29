# Code coverage next to the mutation score

Every report shows the line, branch and method coverage of the project next to its mutation score, new in 1.0.0-preview8. It
works for all languages that mutate.net mutates in their source code. Lines are counted as the language's usual coverage tool counts them, such as
[Coverlet](https://github.com/coverlet-coverage/coverlet) for C#. [Lambdas and an `if` without `else`](#two-gaps-that-other-tools-hide) are told more exactly
than some of those tools do. Where a language's tools cannot tell a figure, the report says so.

```text
Mutants   556: Killed 86.7% (482) · Survived 4.0% (22) · No coverage 9.4% (52)
...
Code coverage: lines 91.3% (390/427) · branches 92.9% (234/252) · methods 76.8% (43/56)
```

Coverage says which code the tests run. The mutation score says which code they check. High coverage with a low score means tests
that run the code without looking at the result.

## What each language has

| Language | Lines | Branches | Methods | Measured with | What you need |
| --- | --- | --- | --- | --- | --- |
| C#, F# | Yes | Yes | Yes | Counters in a copy of the assembly, counted as Coverlet does | Nothing |
| JavaScript, TypeScript | Yes | Yes | Yes | Counters in the code while it loads, placed as Istanbul does | Nothing |
| Python | Yes | Yes | Yes | `sys.monitoring`, counted as coverage.py does | Python 3.12 or later |
| Java | Yes | Yes | Yes | JaCoCo 0.8.16 | Nothing: Maven or Gradle fetches it once, as it does the project's packages |
| C, C++ with GCC | Yes | Yes | Yes | GCC's own counters and `gcov` | `gcov`, which comes with GCC |
| C, C++ with Clang | Yes | Yes | Yes | Clang's own counters and `llvm-cov` | `llvm-cov` and Clang's profile library (`libclang-rt-dev` on Debian and Ubuntu) |
| PHP with Xdebug | Yes | Yes | Yes | PHPUnit's own coverage | Xdebug 3 or later |
| PHP with PCOV | Yes | No | Yes | PHPUnit's own coverage | PCOV |
| Go | Yes | No: Go counts statements only | Yes | `go test -cover` | Nothing |
| Rust | Yes | No: stable Rust does not count them | Yes | The compiler's own counters, as cargo-llvm-cov does | `rustup component add llvm-tools` |
| C, C++ with Visual C++ | No | No | No | The compiler has no such counters | |
| Assembly, and compiled code (`--wasm`, `--native`, `--llvm`) | No | No | No | | |

A report never guesses: without what it needs, a run ends as usual, and the line `Code coverage` says `not measured` and why.

## Two gaps that other tools hide

New in Preview 9, in every language that has the figure:

- **A lambda that never ran.** `none.Select(n => n + 1)` runs the line, but not the lambda when `none` is empty. The lambda counts as a method that is not
  covered, and its line as partly covered: amber in the HTML report, and in `partlyCoveredLines`. The line itself still counts as covered.
- **An `if` without `else` whose condition was only ever true.** The code after it runs either way, so that code says nothing about the condition. A branch
  counts only when the condition itself went that way.

```csharp
if (total > 10)          // partly covered: total was never 10 or less
{
    off = 1;
}
int sum = none.Select(n => n + 1).Sum();   // partly covered: the lambda never ran
```

On these two cases, the same code and the same run (C#, debug build, Linux, 30 Dec 2026):

| Tool | The `if` | The lambda |
| --- | --- | --- |
| mutate.net | 1 of 2 branches | Method not covered, line partly covered |
| mutate.net, Preview 8 | 2 of 2 branches | Covered |
| coverlet.console 10.1.1 | 1 of 2 branches | Covered |
| dotnet-coverage 18.12.0 (Microsoft) | 2 of 2 branches | Method not covered |

So the figures can be lower than in Preview 8 for the same tests. The code and the tests did not get worse; the gaps were there and are now shown.

Limits: PCOV does not tell closures in PHP, and with PHPUnit 9 the branches are still those PHPUnit counts. C and C++ compilers leave out a lambda that no code
uses at all. All of this costs no time that can be measured, and PHP is faster than in Preview 8
([numbers](performance.md#the-coverage-fixes-of-preview-9)).

## What is counted in C# and F#

| Figure | What it is |
| --- | --- |
| Lines | Lines with code that ran at least once. Blank lines, comments and declarations do not count. |
| Branches | The ways each condition can go: two for an `if`, `?:`, `??` or `&&`, one for each `case`. A branch is covered when the condition was asked and went that way. |
| Methods | Methods, property accessors and constructors with a line of their own, and every lambda and local function, of which some line ran. |

Left out, as in Coverlet:

- code marked `[ExcludeFromCodeCoverage]`: an assembly, a class, a method, a property or an event, with the lambdas and local functions in it;
- generated files under `obj`, sources that come out of a NuGet package, and files that are not on the disk;
- jumps the compiler adds on its own, for `await`, `yield`, `using` and lambdas.

## What is counted in the other languages

- **Files.** The files that mutate.net can mutate, so tests are not among them. `--mutate` narrows them. C# and F# report every file of the project.
- **Lines** are lines on which a statement begins (JavaScript, TypeScript, Python, Go) or that have machine code or bytecode (Java, C, C++, Rust, PHP).
- **Branches** are the ways a condition can go. In JavaScript and TypeScript each operand of `&&`, `||` and `??` is a branch and so is a default value, as
  in Istanbul. In Python a branch is one of the two ways of an `if`, `elif`, `while`, `for` or `case`, as in coverage.py. In PHP they are the ways
  Xdebug saw, so PHPUnit's own figure differs: it counts stretches of code without a jump in them.
- **Methods** are functions, methods and lambdas of which some line ran. PHPUnit counts a method only when all its lines ran, so its own figure can be lower.
- **C++:** GCC sees two ways on after each call that can throw an exception. mutate.net leaves them out. Templates count once, whatever number of types
  they are used with. With Clang, a function in a header that is never called counts as not covered; GCC does not see it.
- **PHP with Xdebug:** branches are known only for files that some test loads. The report says how many files that leaves out.
- **Rust:** code under `#[cfg(test)]` is not counted.
- **Comments that leave code out** work in JavaScript and TypeScript (`istanbul ignore`, `c8 ignore`, `v8 ignore`), Python
  (`# pragma: no cover`) and PHP (`@codeCoverageIgnore`). `GCOV_EXCL_LINE`, which lcov and gcovr read in C and C++, has no effect.

## How it is measured

In every language the tests run once more, over the original code. The next paragraph is about C# and F#; the others are [below](#the-other-languages).

The tests run once more over the original code, with counters placed in a copy of the built assembly. This happens in a test process
and a folder of its own, while mutate.net places the mutants, so it takes little time: see
[performance.md](performance.md#code-coverage-in-the-reports). Your build output is not changed and no package is needed.

The same tests run as for the mutants: `--test-filter`, `--runsettings` and the test projects of the run apply. With a filter, code that only
other tests reach is not covered. In a run with several test projects, a line is covered when any of them runs it. A failing
test does not matter here; what it ran still counts.

Turn it off with `--no-code-coverage` or `"codeCoverage": false` in `mutate.json`, for all languages or for
[one of them](configuration.md).

### The other languages

The measurement works on a copy of the project (JavaScript and TypeScript: with counters added in memory or in a copy, as the test runner needs it) and
runs next to the rest of the run:

- JavaScript, TypeScript, Python, Go, Rust and PHP start right away, while the mutants are placed. Rust compiles the project a second time, with
  counters.
- Java starts when the project is built. It uses the project's own classes, so nothing is compiled again.
- C and C++ start when CMake has configured the project. The project is compiled a second time, with counters, on half of the processor cores.
- Rust, C and C++ keep that second build in the output folder, so the next run compiles only what changed.

`--test-filter` applies in Java, C, C++ and PHP, the languages that have it. With a filter, PHP runs the tests twice: first to learn their names.

## Where it shows

| Report | What it has |
| --- | --- |
| Console | The line `Code coverage` under the score |
| `html`, dashboard | The three figures at the top; a table of every file with its figures and the lines not covered; in the source, a red bar at lines no test runs and an amber one at lines with a branch that did not run |
| `json` | `coverage` on the report and on each project, with `files`, `uncoveredLines` and `partlyCoveredLines` |
| `markdown`, `github` | A table of the three figures |
| `toon` | `codeCoverage` on the report and each project, and `coverageGaps` with the lines to cover |
| `pdf` | The figures in the summary and for each project |
| `--format json` | `codeCoverage` with the three percentages |
| `stryker` | Nothing: Stryker's report schema has no place for it |

The thresholds and the exit code look at the mutation score only.

## Where there are no figures

- **What a language's tools cannot tell**, or a tool that is missing: see [the table](#what-each-language-has).
- **Browser tests in JavaScript** that run through something else than Karma: not measured.
- **.NET tests that run in WebAssembly** (browser test projects): not measured.
- **An assembly without debug symbols**, or with code that is not .NET code (C++/CLI): not measured.
- **A test process that crashes or hangs** during the extra run: not measured. The mutants are tested all the same.

The report says `not measured` and why.

## Next to Coverlet

Checked with coverlet.console 10.1.1 on the samples, the same build and tests, on Linux. Coverlet's figures are of 25 Dec 2026, those of mutate.net of 30 Dec
2026. Covered / total:

| Project | Lines, both | Branches, mutate.net | Branches, Coverlet | Methods, mutate.net | Methods, Coverlet |
| --- | ---: | ---: | ---: | ---: | ---: |
| Calculator (C#) | 390/427 | 234/252 | 233/252 | 43/56 | 43/56 |
| Calculator (F#) | 204/236 | 214/237 | 214/237 | 60/73 | 54/71 |
| Bank.Application | 858/2592 | 344/934 | 344/958 | 243/601 | 120/363 |
| Bank.Domain | 361/464 | 209/338 | 209/338 | 98/125 | 97/124 |
| Bank.Api | 80/97 | 14/20 | 14/20 | 28/29 | 9/13 |
| Bank.Infrastructure | 70/86 | 15/22 | 17/22 | 29/41 | 25/33 |

The lines are the same. The differences in the rest:

- Coverlet counts two jumps that the compiler makes for each `await foreach`. mutate.net leaves them out.
- mutate.net counts every lambda as a method. Coverlet does not when the lambda is within a line of the method around it.
- Two branches in Bank.Infrastructure are not covered here and are in Coverlet: `configure?.Invoke(options)`, which these tests run only one way, and a `switch`
  over a pair of currencies.
- One branch in the Calculator is covered here and not in Coverlet. Why was not found out.

## Next to the tools of the other languages

Checked on the Calculator and Bank samples and on the test projects of mutate.net, on Linux, on 25 Dec 2026:

| Language | Compared with | Lines | Branches | Methods |
| --- | --- | --- | --- | --- |
| Python | coverage.py, on Python 3.12, 3.13 and 3.14 | Same (377/379; Bank 3444/3538) | Same (148/148; Bank 741/814) | Not compared |
| JavaScript, TypeScript | istanbul-lib-instrument, over 828 files | 802 files the same in all three; 26 differ by a few, most of them in functions that are values of class fields and in default values without a name | | |
| C | gcovr | Same (490/495) | Same (323/336) | Same (69/69) |
| C++ (GCC) | gcovr | Same (360/360) | 311/336; gcovr, which keeps one half of each exception branch, 407/432 | Same (61/61) |
| PHP (Xdebug) | PHPUnit's own report | Same (251/251) | Counted in another way since Preview 9: 231/233; PHPUnit 299/301 | 53/53; PHPUnit 51/53, since it wants all lines of a method |
| Java | The figures are JaCoCo's | | | |
| Go, Rust | The figures are those of `go test -cover` and `llvm-cov`, by line | | | |
