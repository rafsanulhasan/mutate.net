# Release plan

What went into the previews 5 to 7 of dotnet-mutate. Most of the ideas come from
[comparison.md](comparison.md), which ranks what mutate.net could take from other mutation tools; the first
three preview5 items were asked for on their own. Each release is published to NuGet only once it is approved.
This page is updated as features land. Previews 8 and 9 are in [the milestones](milestones/README.md#preview-8).

Status: **planned**, **in progress** or **done** (with its pull request).

## 1.0.0-preview5

| Feature | What it adds | Status |
| --- | --- | --- |
| Own dashboard | A self-hostable ASP.NET Core web app that stores mutate.net reports per repository and branch, shows score history and serves score badges, plus a `dashboard` reporter that uploads a run's report with an API key. mutate.net's own; it does not use Stryker's dashboard service. | done ([#48](https://github.com/rafsanulhasan/mutate.net/pull/48)) |
| IL mutation | Mutates the compiled assembly (Mono.Cecil) with the same run-time switches as source mutants, so code that has no hand-written source, such as source-generator output, gets mutants too. Source mutation stays the default. | done ([#49](https://github.com/rafsanulhasan/mutate.net/pull/49)) |
| Incremental file | A portable results file (`--incremental-file`) that can be committed or cached in CI, so another machine reuses earlier verdicts for unchanged mutants and tests. Today's result cache lives in `.mutate` on one machine. Works like Stryker.NET's `--with-baseline` and StrykerJS's incremental file. | done ([#46](https://github.com/rafsanulhasan/mutate.net/pull/46)) |
| Hit limit for endless loops | Counts how often each mutant runs during a test and stops the test once it runs far more often than in the coverage run, reporting it at once (as a hit limit, which since preview7 is a result of its own) instead of waiting out the timeout. In C#, JavaScript/TypeScript, Rust, Go and Python. From StrykerJS. | done ([#40](https://github.com/rafsanulhasan/mutate.net/pull/40), [#42](https://github.com/rafsanulhasan/mutate.net/pull/42)) |
| Score thresholds | `thresholds` (high, low, break) and `--break-at`; the run exits with a failing code below the break score. From Stryker.NET and StrykerJS. | done ([#38](https://github.com/rafsanulhasan/mutate.net/pull/38), [#43](https://github.com/rafsanulhasan/mutate.net/pull/43)) |
| Stryker report format | A reporter that writes the mutation-testing-report-schema JSON, which Stryker's HTML report, stryker-agent and other tools read. | done ([#38](https://github.com/rafsanulhasan/mutate.net/pull/38)) |
| Regex mutators for JS/TS | The C# `regex.*` mutators for regex literals and `new RegExp(...)`, in both JavaScript engines. From StrykerJS. | done ([#39](https://github.com/rafsanulhasan/mutate.net/pull/39)) |
| Smaller test sandboxes | Hard-links the test output into the sandbox instead of copying ~300 MB per test project, deletes it when the run ends (`--keep-work` keeps it), and reports a full disk in one line instead of a stack trace. Asked for on its own. | done ([#41](https://github.com/rafsanulhasan/mutate.net/pull/41)) |
| Solution-wide runs | `--solution app.slnx` mutates every non-test project, finds each one's tests and writes one merged report. From Stryker.NET, stryker-netx and StrykerRunner. | done ([#47](https://github.com/rafsanulhasan/mutate.net/pull/47)) |
| Thresholds in reports | Every report shows the thresholds in effect, whether the score passed, and each outcome (killed, survived, ...) as a count and a percentage; `--threshold-high`, `--threshold-low` and `--break-at` set them. Asked for on its own. | done ([#43](https://github.com/rafsanulhasan/mutate.net/pull/43)) |
| Choosing tests | `--test-filter` in `dotnet test --filter` syntax, and a coverage pass in batches that finishes on a 10,000-test suite (it stalled before). Asked for on its own. | done ([#45](https://github.com/rafsanulhasan/mutate.net/pull/45)) |
| Stryker config paths | Paths in a Stryker config resolve from the folder the command runs in, as in Stryker.NET. Asked for on its own. | done ([#44](https://github.com/rafsanulhasan/mutate.net/pull/44)) |
| Docs | The preview4 bug fix in the README, CHANGELOG and release notes; features and mutators in the NuGet readme; preview5 features in [comparison.md](comparison.md). Asked for on its own. | done |

## 1.0.0-preview6

| Feature | What it adds | Status |
| --- | --- | --- |
| Output for agents and CI | A short JSON summary on stdout, stable exit codes (passed, survivors, infrastructure error, incomplete), a GitHub Actions job-summary reporter, and commands that query a report (survivors, one mutant). From Walker, FrameShift and stryker-agent. | done (PR 52) |
| Mutant and time budgets | `--max-mutants` and `--time-budget`, spreading the chosen mutants across files and reporting the run as incomplete when the budget ends. From Walker. | done (PR 53) |
| Static mutants | Flag, or optionally skip, mutants in static initializers that need a fresh process. From StrykerJS. | done (PR 57) |
| Equivalent-mutant filters | Skip mutants that cannot change behaviour, such as `x * 1` or `!!b`, and those the semantic model proves identical. From stryker-netx. | done (PR 58) |
| Stronger mutator profile | Opt-in mutators: constant replacement, the full relational matrix, switch-arm deletion, `with`-expression removal, `DateTime` add sign, `StringComparison`, culture and format-provider arguments, optional-argument removal, type-driven return values, exception swap. Also Stryker.NET's mutation levels (Basic, Standard, Advanced, Complete), asked for during preview6. From stryker-netx and FrameShift. | done (PR 61) |
| TypeScript checker | Type-check each JS/TS mutant and report the ones that cannot compile as compile errors. From StrykerJS. | done (PR 59) |
| F# support | An F# language module. From Sabota. | done (PR 62, PR 63) |
| Speed on large real projects | Added during preview6 after an enterprise trial measured preview5 at only 1.0 to 1.5× Stryker.NET: more test hosts, test stages, `--timings`, and a banking-style benchmark solution. | done (PR 60) |
| ConfigureAwait mutant on by default | Keep `async.configure-await-capture` on, with `--exclude-mutator` to opt out (asked for during preview6). | done (PR 61) |
| Consistent C# verdicts | Same results on every run of the same code and tests, and no false kills (asked for during preview6). | done (PR 54, PR 56) |

## 1.0.0-preview7

Every feature below is done, and they are tested together. Released 2026-12-24 on NuGet; the standalone packages are not in the package
managers yet.

| Feature | What it adds | Status |
| --- | --- | --- |
| VSTest support | Run test projects that are not on Microsoft.Testing.Platform (xUnit v2, NUnit, MSTest) in VSTest's own host, kept warm. | done |
| Kill confirmation | Rerun the failing tests of a killed mutant on the original code, to catch flaky tests. From Walker. | done: [kill-confirmation.md](kill-confirmation.md) |
| Suggested tests for survivors | An opt-in step that asks an LLM to propose a test that would kill a surviving mutant. From JitTest. | done: [suggested-tests.md](suggested-tests.md) |
| JavaScript test runners | Mocha, Jasmine, Karma, Cucumber, Tap and a test command next to Vitest and Jest, so every runner of StrykerJS works. Asked for on its own. | done: [javascript-test-runners.md](javascript-test-runners.md) |
| Dashboard as a service and container | `mutate-dashboard service install` (Windows service, systemd, launchd), stand-alone archives, and a smaller image for amd64 and arm64 on Docker Hub (`rafsanulhasan/mutate-dashboard`). Asked for on its own. | done; tested on Windows 11 and Ubuntu 24.04, not on a real Mac: [dashboard.md](dashboard.md) |
| Standalone installers | A Windows installer (winget), `.deb` packages (apt), Homebrew formulas, npm packages and an install script for Linux and macOS that needs no root, with a choice of parts by language (test runners, test frameworks), reporters and other tools; the dashboard as a package of its own. The .NET tool on NuGet stays as it is. Asked for on its own. | done; not run on macOS or Linux arm64: [installation.md](installation.md), [publishing-installers.md](publishing-installers.md) |
| TOON and PDF reporters | `--reporter toon` writes a compact report for language models, `--reporter pdf` one to print or attach (asked for during preview7). | done: [reports.md](reports.md) |
| TUnit support | `[Explicit]`, `[DependsOn]`, filters, test names and reports of TUnit projects handled as TUnit means them, and 40 ms less per test request on Linux for every MTP framework. | done |
| F# mutators level with C# | Every C# mutator whose syntax exists in F# (223, up from 30), profiles and mutation levels for F#, and [a list of all mutators by language](mutators.md). Asked for on its own. | done: [fsharp.md](fsharp.md) |
| FsCheck and CsCheck tests | The same generated inputs in every run, and 17 `property.*` mutators that turn on for the kinds of tests found. | done: [property-testing.md](property-testing.md) |
| Mutators for architecture tests (C#) | Mutants that break the design rules NetArchTest and ArchUnitNET tests check, run against those tests only. | done: [architecture-tests.md](architecture-tests.md) |
| Blazor and bUnit | Mutate `.razor` files (C# and markup), with `blazor.*` mutators for event handlers, binding, parameters, output and rendering. Asked for on its own. | done: [blazor.md](blazor.md) |
