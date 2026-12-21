# Changelog

All notable changes to mutate.net (the `dotnet-mutate` package). The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions are as NuGet shows them. Each release also has
its own notes in [docs/release-notes](docs/release-notes).

## [Unreleased]

### Added

- C# mutators that Stryker.NET has and mutate.net lacked: relational patterns (`is > 0`, switch expression arms and
  `case` labels), `or`/`and` inside larger patterns, collection expressions (`[1, 2]` → `[]`, `[]` → `[default]`),
  array initializers, `string.IsNullOrEmpty`/`IsNullOrWhiteSpace` checks, `Trim()`/`Substring()` → `""`,
  `ElementAt()` on strings → `'\0'`, `yield return`/`yield break`/`goto` removal, `&=`/`|=`/`^=` and shifts to both
  other operators, `>>>`, bool `^` → `==`, `~(a ^ b)`, `+x` → `-x`, `-1` → `1`, `checked(x)` → `x`, emptying an
  `if` or loop body that is a single `return value;`, and Stryker's math swaps (trigonometric functions, `Pow`,
  `Log`, `BitIncrement`, ...).
- Regular expression mutations on the pattern of `new Regex(...)` and the static `Regex` methods: anchors,
  quantifiers (removed, made lazy, bounds moved), character classes (negated, a member removed, ranges narrowed or
  widened, `[\w\W]`), `\d`/`\w`/`\s` shorthands, `\p{...}` categories, capturing groups and lookarounds.
- Conditions that declare out variables (`!d.TryGetValue(k, out var v)`, `int.TryParse(s, out n) && n > 0`) now get
  their `true`, `false`, negation, `!` removal, `==`/`!=` and `&&`/`||` mutants. They change the value in place
  instead of switching between two copies, which would declare the variable twice.

### Changed

- Test sandboxes take almost no disk space: assemblies and native libraries in a test project's output are
  hard-linked instead of copied (other files are still copied, and it falls back to copying on drives without
  hard links). The sandbox is deleted when the run ends, and a crashed run's leftovers are deleted by the next run;
  `--keep-work` keeps them. Running out of disk space now prints one line that says so, instead of a stack trace.

### Fixed

- Two mutants that compile on their own but break flow analysis together (`if (true)` with an emptied
  `{ return -1; }` leaves a variable unassigned) no longer roll back every mutant of the method: they are added one
  at a time and only the one that breaks the build is dropped.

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
