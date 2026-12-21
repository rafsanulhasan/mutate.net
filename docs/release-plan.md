# Release plan

What goes into the next three previews of dotnet-mutate. Most of the ideas come from
[comparison.md](comparison.md), which ranks what mutate.net could take from other mutation tools; the first
three preview5 items were asked for on their own. Each release is published to NuGet only once it is approved.
This page is updated as features land.

Status: **planned**, **in progress** or **done** (with its pull request).

## 1.0.0-preview5

| Feature | What it adds | Status |
| --- | --- | --- |
| Own dashboard | A self-hostable ASP.NET Core web app that stores mutate.net reports per repository and branch, shows score history and serves score badges, plus a `dashboard` reporter that uploads a run's report with an API key. mutate.net's own; it does not use Stryker's dashboard service. | planned |
| IL mutation | Mutates the compiled assembly (Mono.Cecil) with the same run-time switches as source mutants, so code that has no hand-written source, such as source-generator output, gets mutants too. Source mutation stays the default. | planned |
| Incremental file | A portable results file (`--incremental-file`) that can be committed or cached in CI, so another machine reuses earlier verdicts for unchanged mutants and tests. Today's result cache lives in `.mutate` on one machine. Works like Stryker.NET's `--with-baseline` and StrykerJS's incremental file. | planned |
| Hit limit for endless loops | Counts how often each mutant runs during a test and stops the test once it runs far more often than in the coverage run, reporting a timeout at once instead of waiting out the timeout. From StrykerJS. | planned |
| Score thresholds | `thresholds` (high, low, break) and `--break-at`; the run exits with a failing code below the break score. From Stryker.NET and StrykerJS. | planned |
| Stryker report format | A reporter that writes the mutation-testing-report-schema JSON, which Stryker's HTML report, stryker-agent and other tools read. | planned |
| Regex mutators for JS/TS | The C# `regex.*` mutators for regex literals and `new RegExp(...)`, in both JavaScript engines. From StrykerJS. | planned |
| Smaller test sandboxes | Hard-links the test output into the sandbox instead of copying ~300 MB per test project, deletes it when the run ends (`--keep-work` keeps it), and reports a full disk in one line instead of a stack trace. Asked for on its own. | done ([#41](https://github.com/rafsanulhasan/mutate.net/pull/41)) |
| Solution-wide runs | `--solution app.slnx` mutates every non-test project, finds each one's tests and writes one merged report. From Stryker.NET, stryker-netx and StrykerRunner. | planned |

## 1.0.0-preview6

| Feature | What it adds | Status |
| --- | --- | --- |
| Output for agents and CI | A short JSON summary on stdout, stable exit codes (passed, survivors, infrastructure error, incomplete), a GitHub Actions job-summary reporter, and commands that query a report (survivors, one mutant). From Walker, FrameShift and stryker-agent. | planned |
| Mutant and time budgets | `--max-mutants` and `--time-budget`, spreading the chosen mutants across files and reporting the run as incomplete when the budget ends. From Walker. | planned |
| Static mutants | Flag, or optionally skip, mutants in static initializers that need a fresh process. From StrykerJS. | planned |
| Equivalent-mutant filters | Skip mutants that cannot change behaviour, such as `x * 1` or `!!b`, and those the semantic model proves identical. From stryker-netx. | planned |
| Stronger mutator profile | Opt-in mutators: constant replacement, the full relational matrix, switch-arm deletion, `with`-expression removal, `DateTime` add sign, `StringComparison`, culture and format-provider arguments, optional-argument removal, type-driven return values, exception swap. From stryker-netx and FrameShift. | planned |
| TypeScript checker | Type-check each JS/TS mutant and report the ones that cannot compile as compile errors. From StrykerJS. | planned |
| F# support | An F# language module. From Sabota. | planned |

## 1.0.0-preview7

| Feature | What it adds | Status |
| --- | --- | --- |
| Kill confirmation | Rerun the failing tests of a killed mutant on the original code, to catch flaky tests. From Walker. | planned |
| Suggested tests for survivors | An opt-in step that asks an LLM to propose a test that would kill a surviving mutant. From JitTest. | planned |
