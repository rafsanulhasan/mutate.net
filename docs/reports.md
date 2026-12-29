# Report formats

`--reporter` (`-r`, or `"reporters"` in `mutate.json`) picks the reports a run writes to its output folder (`.mutate`).
The default is `json,html`.

| Reporter | File | For |
| --- | --- | --- |
| `json` | `mutate-report.json` | The full report; every other format is made from the same data, and `report` commands read it |
| `html` | `mutate-report.html` | Browsing: each file's source with its mutants |
| `markdown` | `mutate-report.md` | A pull request comment |
| `stryker` | `mutation-report.json` | Tools that read Stryker's mutation-testing-report-schema |
| `toon` | `mutate-report.toon` | Language models |
| `pdf` | `mutate-report.pdf` | Printing, archiving, attaching |
| `github` | the job summary, or `mutate-github-summary.md` | GitHub Actions; see [agent-output.md](agent-output.md) |
| `dashboard` | (an upload) | The mutate.net dashboard; see [dashboard.md](dashboard.md) |

Every format but `stryker` also shows the line, branch and method coverage of the project: see
[code-coverage.md](code-coverage.md).

`toon` and `pdf` are new in 1.0.0-preview7. They work for every language and for solution runs.

## TOON

[TOON](https://github.com/toon-format/spec) (Token-Oriented Object Notation) is a line-based text form of JSON for
language models: a list of objects with the same fields becomes a table with the field names written once. The report
follows version 4.4 of the specification. This one, shortened, is of the Calculator sample with its unit tests and `--confirm-kills`:

```text
score: 86.64
coveredScore: 95.62
level: good
passed: true
...
projects[1]:
  - name: Calculator
    path: /repo/samples/Calculator/csharp/Calculator/Calculator.csproj
    language: csharp
    score: 86.64
    files[7]:
      - path: Arithmetic.cs
        score: 93.53
        mutants[146]{id,line,column,status,mutator,original,replacement,coveringTests,killedBy,killConfirmed,reason}:
          8,16,16,Killed,arith.div-to-mul,left / right,left * right,2,Calculator.UnitTests.ArithmeticTests.Divides,true,null
          69,68,35,Survived,math.floor-to-ceiling,Math.Floor(value),Math.Ceiling(value),7,null,false,null
          ...
```

- `level` is `good`, `warning` or `danger` by the thresholds; `passed` is false below `--break-at`.
- The columns up to `replacement` are always there. `coveringTests`, `killedBy`, `killConfirmed`, `reason`, `static`,
  `origin` and `reused` appear when at least one mutant in the run has a value for them, and then in every table.
- `codeCoverage` has the line, branch and method coverage in percent, and a project's `coverageGaps` lists the lines no test
  runs (`uncoveredLines`) and those with a branch that did not run (`partlyCoveredLines`).
- `audit`, there after a run with [`--audit`](audit.md), names the mutants that were tested again and what came out.
- Stable keys, end positions, test times and phase timings are only in `mutate-report.json`. `id` is the same in both,
  so `dotnet mutate report mutant <id>` shows the rest.

On mutate.net's own core (2,623 mutants) the TOON report is 0.64 MB and about 174,000 tokens, against 2.59 MB and
648,000 tokens for `mutate-report.json`. Part of that is the fields left out: the same data as JSON without spaces is
247,000 tokens. How this was counted: [benchmarks.md](benchmarks.md#report-formats).

## PDF

The PDF (A4) has three parts, with bookmarks for each part and each file:

- **Summary:** the mutation score and covered-code score against the thresholds, every outcome as a count, a share and
  a stacked bar, the counts of what is not a mutant (timeouts, hit limits, compile and runtime errors, ignored), the code coverage, and notes on an incomplete run, static mutants, flaky tests and projects that failed.
- **Files:** the score and the killed, survived and uncovered mutants of each file.
- **Undetected mutants:** every survived or uncovered mutant with the whole source line before and after. A change longer
  than 12 lines is cut.

Killed mutants are counted but not listed. A project with many undetected mutants gives a long PDF (84 pages for 942
of them).

The PDF uses the fonts every PDF reader has built in, which cover Western European characters. Any other character
shows as its escape: `日` is printed as `\u65e5`. The text can be selected and searched, but the PDF is not tagged for
screen readers; use the HTML report for that.
