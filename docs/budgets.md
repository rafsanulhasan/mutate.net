# Mutant and time budgets

A large code base can have more mutants than a pull request build has time for. `--max-mutants` and
`--time-budget` cap the work a run does. Mutants left out stay out of the score, and the run says it is incomplete.

```powershell
dotnet mutate --max-mutants 200          # test at most 200 mutants
dotnet mutate --time-budget 10m          # start no new mutant after 10 minutes of mutant testing
dotnet mutate --time-budget 1h30m --incremental   # chip away at a big suite, run after run
```

```json
{
  "maxMutants": 200,
  "timeBudget": "10m"
}
```

| Option | mutate.json | Meaning |
| --- | --- | --- |
| `--max-mutants <n>` | `"maxMutants": n` | Test at most n mutants (n at least 1). |
| `--time-budget <time>` | `"timeBudget": "<time>"` | Start no new mutant once the mutant phase has run this long. |

**Durations.** `90s`, `5m`, `1h30m`, `2m30s`, `1.5h`, `500ms`, a plain number of seconds (`300`), or `hh:mm:ss`.
Units go largest first, each once. In mutate.json the value is a string (`"300"`, not `300`).

## What counts

Only mutants that need a test run use a budget. These cost nothing and are always in the report:

- mutants whose verdict is reused from the result cache or the incremental file;
- mutants no test reaches (`NoCoverage`), which the coverage pass finds for free;
- mutants `--since` leaves out (unchanged files);
- compile errors, static mutants that `--ignore-static` leaves out, and mutants a suppression comment turns off.

The coverage pass always runs in full. `--time-budget` counts from its end: the budget covers only the mutant
phase. That phase depends on the mutants and not on how long the build or the test discovery took, so the same budget
covers about the same work from run to run.

## Which mutants are picked

The picked mutants are spread over the code instead of being the first n. The run goes round the files in turn.
Within a file it goes round the mutator groups (`arith`, `eq`, `string` and so on), and within a group it takes the
mutants in the order of their keys. A key is a hash of the mutant's code and its place in the member. So 20 mutants
out of 400 in 10 files are 2 a file, of different kinds. The files are taken in the order of a hash of their path,
so a small n is not always taken from the files that sort first.

The order depends only on the code, so two runs over the same code pick the same mutants. An edit changes the order
only near the code it touches. With `--max-mutants` alone, the picked mutants then run longest first, as in a full
run. With `--time-budget`, mutants start in the spread order, so wherever the budget runs out, the ones tested
are spread too.

**Time budget and running mutants.** When the budget is used up, no new mutant starts. Mutants already running
finish and keep their verdicts, each within its own time limit. The mutant phase can therefore go past the budget
by up to one mutant's time limit. A mutant that a limit stopped and that has had no [second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) by then
is `Unconfirmed`, and the next run tests it again.

## Untested mutants

A mutant left out by a budget is `Ignored`, with a reason that starts `Not tested:`:

- `Not tested: outside the --max-mutants budget of 200.`
- `Not tested: the --time-budget of 10m ran out before it started.`

`Ignored` mutants are not in the mutation score, so a budget never adds survivors or no-coverage mutants. The score
of an incomplete run covers the mutants it tested, together with the free ones listed above. Untested mutants are
not saved to the result cache or the incremental file. The next run tests them, and with `--incremental` a series
of budgeted runs covers the whole code base. On the Calculator sample, `--max-mutants 10` run three times tested
10, then 10 more with 10 reused, then the last 10 with 20 reused. The third run was complete.

## An incomplete run

A run in which a budget left mutants untested is incomplete:

- The console summary prints an `INCOMPLETE` line that names the budget and how many mutants it left. The run
  ends with `The run is incomplete (...). Exiting with code 4.`
- `mutate-report.json` has `"incomplete": true`, `"incompleteReason"` (the same text) and `"untested"` (the
  count). A complete run has `"incomplete": false` and neither of the other two fields.
- The Markdown and HTML reports show an "Incomplete run" note.
- The exit code is **4**. Only a failed run (1) takes precedence; an incomplete run's score is not judged, so it
  never exits with 3 (below `--break-at`) or 5 (`--fail-on-survivors`).

A budget that covers every mutant that needs a test run leaves the run complete, and its exit code is that of any
other run (0, or 3 or 5 when the score or a survivor fails it).

## A run that is stopped

Ctrl+C, Ctrl+Break on Windows, the stop signal that CI servers and containers send (SIGTERM) and a closed terminal all end a run the same way, in every language:

- The mutants being tested are given up at once. The verdicts so far are kept, except those from the last 200 ms, because the signal can reach
  a test process first and make it look like a killed mutant. C# and F# runs take up to 5 seconds to check the verdicts they have.
- The reports are written, and the mutants without a verdict are `Ignored` ("Not tested: the run was stopped before.").
- The verdicts are saved, so the next run tests only the rest. On the Calculator in C#, a run stopped after 42 of 604 mutants was followed by one that
  tested 562.
- The test processes end and the work folder is deleted. The exit code is 4.

Closing the window on Windows differs in two ways. Windows reports the exit code 0xC000013A instead of 4, and because it ends the test processes too, some more
of the last verdicts can be missing. The next run tests those mutants again.

Asked a second time, more than a second later, the process ends at once.

A run that is killed (`kill -9`, or by a system without memory) cannot do any of this. C#, F# and the other languages save their verdicts every 10 seconds
for that case, and the next run cleans up the work folder. On Linux a test that a mutant made loop ends by itself soon after.

Two runs cannot share an output folder. The second one stops with exit code 1 and a message; `--output` gives it a folder of its own.

Budgets sit in the scheduler that every language shares, so they work the same for C#, F#, JavaScript/TypeScript,
Rust, Go, Python, Java, C, C++ and PHP, and for solution runs, where the budget is for the whole solution.
