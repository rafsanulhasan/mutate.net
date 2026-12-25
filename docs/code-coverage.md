# Code coverage next to the mutation score

Every report on a C# or F# project shows the line, branch and method coverage of the project next to its mutation score, new
in 1.0.0-preview8. The figures are those a coverage tool such as [Coverlet](https://github.com/coverlet-coverage/coverlet) gives for the same tests.

```text
Mutants   556: Killed 86.7% (482) · Survived 4.0% (22) · No coverage 9.4% (52)
...
Code coverage: lines 91.3% (390/427) · branches 92.9% (234/252) · methods 76.8% (43/56)
```

Coverage says which code the tests run. The mutation score says which code they check. High coverage with a low score means tests
that run the code without looking at the result.

## What is counted

| Figure | What it is |
| --- | --- |
| Lines | Lines with code that ran at least once. Blank lines, comments and declarations do not count. |
| Branches | The ways each condition can go: two for an `if`, `?:`, `??` or `&&`, one for each `case`. A branch is covered when the code it leads to ran. |
| Methods | Methods, property accessors, constructors, lambdas and local functions with a line of their own, of which some line ran. |

Left out, as in Coverlet:

- code marked `[ExcludeFromCodeCoverage]`: an assembly, a class, a method, a property or an event, with the lambdas and local functions in it;
- generated files under `obj`, sources that come out of a NuGet package, and files that are not on the disk;
- jumps the compiler adds on its own, for `await`, `yield`, `using` and lambdas.

## How it is measured

The tests run once more over the original code, with counters placed in a copy of the built assembly. This happens in a test process
and a folder of its own, while mutate.net places the mutants, so it takes little time: see
[performance.md](performance.md#code-coverage-in-the-reports). Your build output is not changed and no package is needed.

The same tests run as for the mutants: `--test-filter`, `--runsettings` and the test projects of the run apply. With a filter, code that only
other tests reach is not covered. In a run with several test projects, a line is covered when any of them runs it. A failing
test does not matter here; what it ran still counts.

Turn it off with `--no-code-coverage` or `"codeCoverage": false` in `mutate.json`.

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

- **Other languages than C# and F#:** not measured yet. Their reports are as before.
- **Tests that run in WebAssembly** (browser test projects): not measured.
- **An assembly without debug symbols**, or with code that is not .NET code (C++/CLI): not measured.
- **A test process that crashes or hangs** during the extra run: not measured. The mutants are tested all the same.

In all but the first case the report says `not measured` and why.

## Next to Coverlet

Checked with coverlet.console 10.1.1 on the samples, the same build and tests, on Linux, on 25 Dec 2026. Covered / total:

| Project | Lines, both | Branches, mutate.net | Branches, Coverlet | Methods, mutate.net | Methods, Coverlet |
| --- | ---: | ---: | ---: | ---: | ---: |
| Calculator (C#) | 390/427 | 234/252 | 233/252 | 43/56 | 43/56 |
| Calculator (F#) | 204/236 | 214/237 | 214/237 | 54/67 | 54/71 |
| Bank.Application | 858/2592 | 344/934 | 344/958 | 120/363 | 120/363 |
| Bank.Domain (VSTest) | 361/464 | 210/338 | 209/338 | 97/124 | 97/124 |
| Bank.Api | 80/97 | 14/20 | 14/20 | 9/10 | 9/13 |
| Bank.Infrastructure | 70/86 | 17/22 | 17/22 | 25/33 | 25/33 |

The lines are the same. The differences in the rest:

- Coverlet counts two jumps that the compiler makes for each `await foreach`. mutate.net leaves them out.
- Coverlet counts lambdas and closures without a line of their own as methods. mutate.net does not.
- One branch in the Calculator and one in Bank.Domain are covered here and not in Coverlet. Why was not found out.
