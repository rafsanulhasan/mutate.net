# Changelog

All notable changes to mutate.net (the `dotnet-mutate` package). The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions are as NuGet shows them. Each release also has
its own notes in [docs/release-notes](docs/release-notes).

## [1.0.0-preview5] - not released yet

### Added

- Own dashboard: a self-hosted ASP.NET Core app (`src/Mutate.Dashboard`, SQLite, Docker image) that keeps every
  report per project and branch, charts the score over time and serves badges, and a `dashboard` reporter
  (`--dashboard-url`, `--dashboard-project`, `--dashboard-version`, `--dashboard-module`, `MUTATE_DASHBOARD_API_KEY`).
- IL mutation (`--il off|generated|all`, `ilMutation`): mutates source-generator output, or every method, in the
  compiled assembly with Mono.Cecil; 37 `il.*` mutators behind the same run-time switches as source mutants.
- Portable incremental file: `--incremental`, `--incremental-file`, `--no-incremental`, `--force`;
  `incremental`/`incrementalFile` in mutate.json. Stryker's `baseline` maps to it.
- Hit limit for endless loops in C#, JavaScript/TypeScript, Rust, Go and Python (`--hit-limit-factor`, `hitLimitFactor`).
- Score thresholds and exit code: `--threshold-high`, `--threshold-low`, `--break-at` (`-b`), `thresholds` in
  mutate.json; a score below the break threshold exits with code 3. Stryker's `thresholds` and `break-at` are read.
- Every report shows the thresholds, whether the score passed, and each outcome as a count and a percentage.
- `stryker` reporter: `mutation-report.json` in Stryker's mutation-testing-report-schema.
- Regex mutators for JavaScript/TypeScript (regex literals and `RegExp(...)` patterns), in both engines.
- Solution-wide runs: `--solution`, `--project-filter`, `solution`/`projectFilter` in mutate.json.
- Choosing tests: `--test-filter` (also `--test-case-filter`, `testFilter`), in `dotnet test --filter` syntax.
- `--base-path` for `migrate`.

### Changed

- Test sandboxes take almost no disk space: assemblies and native libraries are hard-linked, the sandbox is
  deleted after the run (`--keep-work` keeps it) and a full disk is reported in one line.
- Large test suites run their coverage pass in batches, with progress and the time left.
- Paths in a Stryker config are resolved from the folder the command runs in, as Stryker.NET does.

### Fixed

- A run against a suite of about 10,000 tests gave no result for over 25 minutes; its coverage pass now takes about
  a minute.
- A cancelled test run's results could be counted for the next mutant.

## [1.0.0-preview4] - 2026-12-21

### Added

- C# mutators that close the gaps with Stryker.NET: relational patterns, collection expressions, array
  initializers, string checks and methods, `yield`/`goto` removal, more operator swaps and the full math table.
- Regex pattern mutations (`regex.*`).
- Condition mutants on conditions that declare out variables.
- Stryker.NET migration guide in the NuGet readme and in `docs/migrating-from-stryker.md`.

### Fixed

- Mutants that break definite assignment together no longer drop every mutant of the method.

## [1.0.0-preview3] - 2026-12-21

### Added

- Reads Stryker.NET configs: `stryker-config.json` is used when there is no `mutate.json`, and `--config` / `-c`
  (also `-f` / `--config-file`) takes a Stryker config, converted in memory.
- `migrate` command with `--source` and `--target` to convert Stryker.NET configs, including focused ones, to
  mutate.json files.
- Run from a test project's folder, as with Stryker.NET: the referenced project is mutated.
- "still ..." progress lines and step durations for slow build, load and test steps.
- `--verbose` / `-v` with timestamps and per-step details.

## [1.0.0-preview2] - 2026-12-21

### Fixed

- C# test projects that were never built now build before the run.
- The Go engine works with Go 1.27 export data.
- The version is shown as NuGet shows it.

### Changed

- Python runs instrumented function copies only while one of their mutants is active (faster runs).

## [1.0.0-preview1] - 2026-12-21 (unlisted)

### Added

- First public preview: C#, JavaScript/TypeScript (Vitest, Jest), Rust, Go and Python; mutant schemata, per-test
  coverage, warm test hosts, incremental runs, JSON/HTML/Markdown reports.

[Unreleased]: https://github.com/rafsanulhasan/mutate.net/compare/v1.0.0-preview4...HEAD
[1.0.0-preview4]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview4
[1.0.0-preview3]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview3
[1.0.0-preview2]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview2
[1.0.0-preview1]: https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview1
