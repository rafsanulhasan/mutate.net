# Milestones

What each milestone of mutate.net covers and where it stands. Milestones 1 to 9 built the core and the first languages.
Since then each preview release is a milestone; [the release plan](../release-plan.md) has previews 5 to 7 feature by feature.

Status: **done**, **in progress**, **planned**, **to be decided** or **proposed** (suggested, not approved yet).

| Milestone | What it covers | Status |
| --- | --- | --- |
| M1 | Load a C# project, find its mutants and compile them all into one assembly ([measurements](../performance.md)) | done |
| [M2](m2.md) | Run the tests against every mutant | done |
| [M3](m3.md) | Incremental runs and reports | done |
| [M4](m4.md) | JavaScript and TypeScript, with Vitest | done |
| [M5](m5.md) | Jest | done |
| [M6](m6.md) | The JavaScript engine in Rust | done |
| [M7](m7.md) | Rust | done |
| [M8](m8.md) | Go | done |
| [M9](m9.md) | Python | done |
| [Preview 5](../release-plan.md#100-preview5) | Dashboard, IL mutation, incremental file, hit limit, solution-wide runs | done, released 2026-12-21 |
| [Preview 6](../release-plan.md#100-preview6) | F#, agent and CI output, budgets, mutator profiles, speed on large solutions | done, released 2026-12-22 |
| [Preview 7](#preview-7) | VSTest and TUnit, every StrykerJS test runner, Blazor, installers | done, released 2026-12-24 |
| [Preview 8](#preview-8) | Java, C, C++ and PHP, Playwright.NET, projects and live runs in the dashboard, WASM | in progress |
| [Preview 9](#preview-9) | Verdicts you can trust, and fitting into the tools people already use | proposed |

## Preview 7

Status: done. Released on 2026-12-24 as `1.0.0-preview7`. See [the release notes](../release-notes/1.0.0-preview7.md).

| Item | Status |
| --- | --- |
| VSTest projects (xUnit v2, NUnit, MSTest) and TUnit projects | done |
| [Every test runner StrykerJS supports](../javascript-test-runners.md) | done |
| [F# mutators level with C#](../fsharp.md) | done |
| Mutators for [Blazor components](../blazor.md), [architecture tests](../architecture-tests.md), and [FsCheck and CsCheck tests](../property-testing.md) | done |
| [Kill confirmation](../kill-confirmation.md) and [suggested tests for survivors](../suggested-tests.md) | done |
| [TOON and PDF reports](../reports.md) | done |
| [Dashboard as a service and container](../dashboard.md) | done; not tested on a Mac |
| [Standalone installers](../installation.md) for Windows, Linux and macOS | done; not tested on a Mac, and not in winget, apt, Homebrew or npm yet |

## Preview 8

Status: in progress. Nothing below is released yet.

| Item | What it adds | Status |
| --- | --- | --- |
| Java, C, C++ and PHP | Four more languages on the same core and the same command. | in progress |
| [Playwright.NET mutators](../playwright.md) (C#) | Mutants for browser tests written with Playwright.NET, tried on the Calculator and Bank samples. | done |
| [Projects in the dashboard](../dashboard.md#add-projects) | Add a project from a folder or any git address: GitHub, GitLab, Bitbucket or self-hosted. The dashboard can also run the mutation tests itself, which stays off until an admin switches it on. | done |
| [Live runs in the dashboard](../dashboard.md#watch-a-run-live) | mutate.net sends results to the dashboard while a run is going, and developers watch it live. Switched on by a command-line option or a setting in the config file. | done |
| Dashboard on Blazor | The dashboard's pages move to Blazor's auto render mode. | done |
| [Sign-in for the dashboard](../dashboard.md#ask-for-a-sign-in) | With a read key set, every page, the API and live runs need a key or a sign-in. | done |
| [Mutation at WASM level](../wasm.md) | Mutants placed in compiled WebAssembly (Rust, C and C++), which runs its tests in a built-in runtime. | done |
| Mutation of bytecode or assembly, in every language | Being assessed first: whether it is feasible, and whether it makes runs faster. | to be decided |
| Comparison with Mutato | A benchmark against [Mutato](https://mutato.dev/), and its place in [the comparison](../comparison.md#next-to-mutato-a-new-c-and-f-tool). | done |

## Preview 9

Status: proposed. The list comes from reviews of preview 7 and is not approved yet, so items can still change, move or drop out.

| # | Item | What it would add |
| ---: | --- | --- |
| 1 | Bank score against Stryker.NET | An explanation, mutant by mutant, of why the two tools score the Bank sample differently. |
| 2 | No stale verdicts | A mutant is tested again when code its tests reach, a package, the SDK or a build setting has changed ([today's limit](../incremental.md)). Rust verdicts are reused too. |
| 3 | Hand-edit tests for every language | Proof that a switched-on mutant behaves exactly like the same edit made by hand, as F# has today. |
| 4 | `--audit <percent>` | Tests a share of the mutants again with every test in a fresh process, and reports any difference. |
| 5 | Real .NET projects | A list of known open-source projects that says whether mutate.net works on each. |
| 6 | Faster Vitest runs | Closes the gap with StrykerJS on Vitest. |
| 7 | SARIF and GitLab reports | Survivors in GitHub code scanning and GitLab Code Quality. |
| 8 | Mutation Server Protocol | Mutants in editors such as VS Code. |
| 9 | MCP server | Lets coding agents run mutate.net and read its results. |
| 10 | `.runsettings` | VSTest projects that depend on the file run as they do in `dotnet test`. |
| 11 | Cheaper .NET test requests | Closes most of the gap with [Mutato](../performance.md#what-mutato-shows), which spends about 4 ms per mutant on unit tests where mutate.net spends 48 ms. Would come first. |
