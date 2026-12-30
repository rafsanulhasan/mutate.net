# Output for agents and CI

A mutation run is often read by a program: a CI job that gates a pull request, or a coding agent that wants the
surviving mutants so it can write the missing tests. mutate.net gives such readers four things: a JSON summary on
stdout, stable exit codes, a GitHub Actions reporter, and commands that query an existing report.

## `--format json`

```powershell
dotnet mutate --format json            # or "format": "json" in mutate.json; the command line wins
```

With `json`, every human line (steps, progress, the text summary, warnings) goes to **stderr**, and **stdout** carries
exactly one line: a compact JSON object, printed when the run ends, whatever the outcome (even when the project is not
found or the run is cancelled, with the fields it could fill). Only a command line that cannot be read, such as one with
an unknown option, and a full disk end the run without it. The default, `text`, prints as before.

```json
{"tool":"mutate.net","version":"1.0.0-preview8","exitCode":5,"result":"survivors","complete":true,
 "incompleteReasons":[],"kind":"project","target":"/repo/samples/Calculator/csharp/Calculator/Calculator.csproj",
 "score":61.54,"scoringRule":2,"coveredScore":80,
 "thresholds":{"high":80,"low":60,"break":0,"level":"danger","passed":true},
 "counts":{"total":39,"killed":22,"timeout":0,"hitLimit":2,"survived":6,"noCoverage":9,"pending":0},
 "notCounted":{"unconfirmed":0,"compileError":2,"runtimeError":0,"ignored":0},
 "tests":7,"tested":30,"reused":0,"durationMs":12838,
 "reports":["/repo/.mutate/mutate-report.json"],
 "survivors":[{"id":4,"project":"Calculator","file":"Calculator.cs","line":9,"column":13,
               "mutator":"conditional.to-false","original":"b == 0","replacement":"false"}]}
```

(Shown wrapped here; it is printed on one line.)

| Field | Meaning |
| --- | --- |
| `exitCode`, `result` | The process exit code and its name: `passed`, `failed`, `usage-error`, `score-below-break`, `incomplete`, `survivors`. |
| `complete`, `incompleteReasons` | False, with the reasons, when the run stopped before testing every mutant. |
| `kind`, `target` | `project` or `solution`, and its file. A run over a list of projects has the kind `projects` and no `target`. |
| `targets` | The project files of a run over several projects; for a solution run, only those named next to it. |
| `score`, `coveredScore` | Percentages rounded to two decimals; null when no mutant was tested (`--no-test`). |
| `scoringRule` | 2: confirmed timeouts and hit limits count as killed. 1: they are outside the score, as up to preview8. See [loop-detection.md](loop-detection.md#the-second-look-killed-survived-or-unconfirmed). |
| `thresholds` | High, low and break, the score's level (`good`, `warning`, `danger`) and whether it passed break. |
| `counts` | Mutants per outcome. `total` is their sum. `timeout` and `hitLimit` are the confirmed ones, which count as killed. |
| `notCounted` | What does not count as a mutant, in the total or in the score: `unconfirmed` (stopped by a limit, without a clear answer), compile errors, runtime errors and ignored mutants. |
| `tests`, `tested`, `reused` | Tests found, mutants tested, verdicts reused from the cache or incremental file (when tests ran). |
| `codeCoverage` | The `lines`, `branches` and `methods` the tests run, in percent; null when there are none. Missing when not measured. See [code-coverage.md](code-coverage.md). |
| `durationMs` | Wall time of the run. |
| `reports` | Every file the reporters wrote. |
| `survivors` | Up to 20 surviving mutants, by project, file and line. `report survivors` lists them all. |

`timeout` and `hitLimit` were in `notCounted` in preview7 and preview8. Apart from that, the fields are only added to, never renamed or removed, within a major
version.

## Exit codes

| Code | Meaning |
| --- | --- |
| 0 | Success. |
| 1 | The run failed: the project did not load or build, the tests fail without any mutant, a project of a solution failed, or another run is using the output folder. |
| 2 | Bad arguments or config. That includes `--mutate` patterns that match no file and names of mutators that do not exist, in settings, comments, attributes and `.editorconfig`. |
| 3 | The mutation score is below `--break-at` (`thresholds.break`). |
| 4 | The run is incomplete: stopped (Ctrl+C or SIGTERM), out of budget, or out of memory before it had tested every mutant it set out to test. The score is partial and is not judged against the thresholds. |
| 5 | A mutant survived that [`.editorconfig`](leaving-mutants-out.md#levels-in-editorconfig) makes an error, or `--fail-on-survivors` (`"failOnSurvivors": true`) is set and one survived that it does not make a suggestion or silent. |

When several apply, the first in this order wins: 1, 4, 3, 5. Code 2 is decided before any mutant is tested.

Code that stops a run early marks it incomplete through `RunCompletion.MarkIncomplete(reason)`
(`SchedulerOptions.Completion`); the reason is printed and listed in `incompleteReasons`.

## The `github` reporter

```yaml
- name: Mutation testing
  run: dotnet mutate --reporter json,html,github --break-at 60
```

- **Job summary.** A Markdown summary (the score against the thresholds, the outcome table, the top 20 survivors and,
  for a solution, a row per project; built on the `markdown` reporter) is appended to the file in
  `$GITHUB_STEP_SUMMARY`. Outside Actions it is written to `<output>/mutate-github-summary.md`.
- **Annotations.** When `GITHUB_ACTIONS=true`, each survivor (at most 50, then a notice with the rest's count) is
  printed as a `::warning file=...,line=...,col=...::` workflow command, so it shows on the pull request's diff. Paths
  are relative to `$GITHUB_WORKSPACE`. With `--format json` they are printed on stderr with the other human lines; the
  runner reads workflow commands from both streams.

## The `toon` reporter

`--reporter toon` writes the whole report to `<output>/mutate-report.toon` in TOON, a compact text form of JSON for
language models (about a quarter of the tokens of `mutate-report.json` on our own code). See [reports.md](reports.md#toon).

## Settings in TOON

An agent can write the settings in TOON too: `mutate.toon` instead of `mutate.json`, with the same names. See
[configuration.md](configuration.md#toon-for-ai-agents).

## Querying a report

These read `.mutate/mutate-report.json` (or `--report <path>`) and run nothing.

```powershell
dotnet mutate report survivors                            # every surviving mutant: id, file:line:column, change, mutator
dotnet mutate report survivors --file "Savings/**" --file "**/CarLoanCalculator.cs" --format json
dotnet mutate report mutant 42                            # by id, or by its 32-digit key
dotnet mutate report mutant 42 --format json
```

`--file` globs match the file's path relative to its project, or `project/path` for a solution's report. `report
mutant` shows the status and its reason, the project, the location, the mutator, original → replacement, how many tests
cover the mutant, the test that killed it and how long its tests ran, when the run recorded them. Both exit with 1
when the report or the mutant is not found and 2 on bad arguments.
