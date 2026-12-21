# Changelog

All notable changes to mutate.net (the `dotnet-mutate` package). The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions are as NuGet shows them. Each release also has
its own notes in [docs/release-notes](docs/release-notes).

## [Unreleased]

### Added

- `--include-mutator` and `includeMutators`: turn on C# mutators that are off by default.

### Changed

- The `ConfigureAwait(false)` mutant (`async.configure-await-capture`) is off by default. Any test that reached the
  await killed it, so it counted as caught even when the same change made by hand passed every test. Scores of
  projects that use `ConfigureAwait(false)` can go down.

### Fixed

- C#: verdicts could differ between runs of the same code and tests.
  - A run stopped at its first failure went on in the warm test host while the next mutant was tested, so its tests
    could fail, time out or use up the hit limit of a mutant that was not theirs. The host now ends a run before it
    takes the next; one that does not stop within 2 seconds is replaced.
  - Failures of a stopped run that were still being read could count against the next mutant, which was then reported
    as killed within a few milliseconds by a test that passes with it. Each result now belongs to the run it came from.
  - Code that fills state the process keeps (a cache, a lazily loaded table) was tested only if the host had not run
    it yet, and could leave a mutated value behind for later mutants. The coverage pass now runs each test twice to
    find such code, and tests that pass only once per process; their mutants run in a fresh host. Expect the coverage
    pass to take up to twice as long, and some mutants that wrongly survived to be killed.
  - A mutant could be reported as killed because an earlier mutant had left the test host in a bad state. The killing
    tests now run again in the same host with no mutant active, 25 kills at a time; if one fails, the host is replaced
    and the mutants judged there since the last check are tested again.
  - A slow run is no longer a timeout while its tests keep finishing, up to three times the time limit.
  - The killing test in reports was picked at random among the failed ones; it is now the first by name.
  - Verdicts saved by earlier versions (`mutate-cache.json`, `mutate-incremental.json`) may hold such results, so
    they are ignored: the first run with this version tests every mutant again.

## [1.0.0-preview5] - 2026-12-21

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
