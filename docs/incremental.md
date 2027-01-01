# Incremental file

`--incremental` keeps mutation verdicts in a portable file, `mutate-incremental.json`, that you commit to the
repository or keep in a CI cache. A later run in any folder and on any machine with the same operating system (a fresh clone, a CI runner) reuses
each verdict that nothing has changed for, and tests only the rest. It is mutate.net's answer to
Stryker.NET's `--with-baseline` (a baseline report stored per branch) and StrykerJS's `--incremental` with
`incrementalFile` (`reports/stryker-incremental.json`).

```powershell
dotnet mutate --incremental                    # read and update mutate-incremental.json
dotnet mutate --incremental-file ci/mutants.json
dotnet mutate --incremental --force            # retest everything, then write a fresh file
```

```json
{
  "incremental": true,
  "incrementalFile": "mutate-incremental.json"
}
```

| Option | mutate.json | Meaning |
| --- | --- | --- |
| `--incremental` | `"incremental": true` | Read the incremental file before testing and write it after. Off by default. |
| `--no-incremental` | `"incremental": false` | Turn it off for one run when mutate.json turns it on. |
| `--incremental-file <path>` | `"incrementalFile": "<path>"` | Where the file is. Turns incremental on. A command-line path is relative to the current folder; a mutate.json path, to mutate.json. |
| `--force` | | Reuse nothing: test every mutant, and still write a fresh result cache and incremental file. |
| `--no-result-cache` | | Reuse nothing and write nothing. Not allowed with `--incremental`. |

**Default location.** `mutate-incremental.json` beside `mutate.json` (or in the current folder when there is
none), not in the output folder. The output folder (`.mutate`) holds the mutated assembly, sandboxes and reports:
it is usually git-ignored and wiped by clean builds, so a file you mean to commit or cache must not live there.
StrykerJS puts its file in `reports/` for the same reason its reports live there; you can do the same with
`--incremental-file reports/mutate-incremental.json`.

The run prints what it reused. Here `a + b` in `Add` became `b + a`; the second mutant is in a [static field](static-mutants.md), for which every test counts:

```
Incremental file: mutate-incremental.json has 30 verdicts; 1 of 2 mutated files changed since it was written
...
Incremental file: wrote mutate-incremental.json: 28 verdicts reused, 2 tested
Tests     7, 2 mutants tested, 28 reused from earlier runs
```

Each mutant in `mutate-report.json` has `"reused": true` when its verdict came from an earlier run; the HTML report
marks it "reused from an earlier run", and the Markdown report counts reused verdicts under the score table.

## When a verdict is reused

Exactly as for the [result cache](milestones/m3.md#result-cache): a mutant's verdict is reused when

1. its **mutant key** is in the file. The key ([MutantKey](../src/Mutate.Core/MutantKey.cs)) is the fingerprint
   of the mutated code region: a hash of the file's project-relative path, the enclosing member's path and its
   tokens (whitespace and comments ignored), the mutator and the mutant's position inside the member. Every
   language computes it the same way. Editing the member gives its mutants new keys, so they are tested again;
   editing another member, or reformatting, leaves them alone;
2. the **same tests** cover it now (by full test name, from this run's coverage pass); and
3. each covering test has the **same fingerprint** as when the verdict was recorded. The fingerprint covers what the test depends on.

What a test depends on, by language:

| Language | A test's fingerprint covers |
| --- | --- |
| C#, F#, Razor | The code that the test can reach, read from the compiled assemblies: the test, the rest of its class without the other tests, its fixtures and base classes, the code under test, its helpers and their helpers, shared and generated files. Besides that, what counts for every test: set-up code, files next to the test application, the versions of the packages and the runtime, and the operating system. |
| JavaScript, TypeScript, Python, Go, Rust, Java, PHP, C, C++ | One hash for all tests: every file of the project and its workspace, files outside it that it names by a path, the installed packages, the version of the language's tools, the test options, and the operating system. |
| Compiled modules (WebAssembly, machine code, LLVM IR) | None: these mutants are always tested again. |

So in C# and F# an edit tests again only the mutants whose tests can reach the edited code. It does not matter how a change got in, because the built application
is compared: a package update, another SDK or a build setting shows as soon as it changes the application. In the other languages **any** edit in the project tests
every mutant again, apart from the run's own files, build output and logs. Those languages do not tell what a test reaches, and a verdict that is tested once too
often costs less than one that is wrong.

**When mutate.net cannot tell** what a test depends on, it is careful:

- code that finds other code by reflection depends on all code of the application; so does a test that reaches a mutant in a way the compiled code does not show;
- the tests of one class depend on each other's code when they can leave something behind for each other: the class has a static field that can change, gets an object from the
  framework (a shared fixture), orders its tests, or runs on NUnit with fields of its own;
- code that reads files depends on every file of the repository;
- code that uses something outside, such as an environment variable, a server or another process, has no fingerprint: its mutants are tested in every run.

Kills, survivors, and the hit limits and timeouts that a [second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) confirmed are
recorded. A survivor in code with threads is recorded once it had its [look with pauses](racing-tests.md). Unconfirmed mutants and runtime errors can depend on the machine and its load, so they are always tested
again, as are mutants with no coverage, which take no test time anyway. The coverage pass itself runs every time:
it is what tells mutate.net which tests cover each mutant now.

**How this is checked.** Tests in mutate.net's own suite change a small project in one way after the other, and compare the run that reuses verdicts with a run with
`--force`: a helper, a helper's helper, a shared file, a test fixture, generated code, a package, the SDK, a build setting and more in C#, and the changes that
apply in F#, JavaScript, Python, Go, Rust, Java, C and PHP. Both runs have to give every mutant the same verdict.

### What is not seen

- Files outside the repository that only the code's own logic leads to, in .NET. In the other languages: files outside the project that no file names by a path.
- What happens inside a package: an environment variable or a server that only a package reads. Clients of well-known databases, queues and clouds are recognized.
- The clock, the time zone, random numbers, and the browser that a test drives.

For these, run with `--force` now and then (for example nightly, or on the main branch), or let [`--audit`](audit.md) check a share of the verdicts in every run.

A file is for one operating system: verdicts from Linux are not reused on Windows, because tests can differ there.

## File format

```json
{
  "version": 5,
  "files": {
    "Calculator.cs": "4f61ec16c062448df2d239db4c0aa6bc"
  },
  "tests": {
    "Calculator.Tests.CalcTests.Add_adds": "bec27dabef7e7f4b9cb28042e7602e25",
    "Calculator.Tests.CalcTests.Power_multiplies": "53d0f0c1b9c6e4a2a7de1b0f6c2e8d94"
  },
  "mutants": [
    {
      "key": "0e5e6ff007b3453ab9598a08f39383d0",
      "file": "Calculator.cs",
      "mutator": "conditional.negate",
      "status": "Killed",
      "killedBy": "Calculator.Tests.CalcTests.Power_multiplies",
      "tests": [
        "Calculator.Tests.CalcTests.Power_multiplies"
      ]
    }
  ]
}
```

- `version`: the format version, 5 since preview9. A file with another version is ignored (every mutant is tested and the file is
  rewritten).
- `files`: each mutated file's path, relative to the project, with forward slashes, and the hash (XxHash128, LF
  line endings) of its content when the file was written. It is informational, for the "N of M mutated files
  changed" line and for tools; reuse is decided per mutant.
- `tests`: every covering test by full name, with its fingerprint. Listed once, so changing one test changes one
  line here plus the entries of the mutants that were tested again.
- `mutants`: one entry per reusable verdict: the mutant key, its file and mutator (for people reading a diff),
  the status (`Killed`, `Survived`, `HitLimit` or `Timeout`), the killing test, the reason of a hit limit or timeout, and the
  names of the tests that covered it.

The file is written to diff well: keys sorted (files and tests by name, mutants by file then key), two-space
indentation, `\n` line endings and a final newline, and nothing that changes from run to run on its own: no
absolute paths, times, durations or tool version. A run that changes nothing writes the same bytes. It is written
to a temporary file and moved into place, so a cancelled run never leaves half a file. Entries for mutants that
no longer exist are dropped.

Keep one file per mutated project (one `mutate.json`, one file). A run writes only the entries for its own
mutants.

## Relation to the result cache

The incremental file and the result cache are one mechanism, [ResultCache](../src/Mutate.Core/ResultCache.cs),
with one format and one set of rules. Every run (unless `--no-result-cache`) reads and writes the local cache,
`.mutate/mutate-cache.json`, on that machine. `--incremental` adds a second copy at a path you choose and keep:

- with `--incremental`, the run starts from the incremental file; when that file does not exist yet, it starts
  from the local cache, so turning incremental on keeps what the machine already knows;
- at the end it writes the same verdicts to both files.

`--since <git-ref>` combines with it: mutants in unchanged files keep a verdict from the file when one applies
and are `Ignored` otherwise. With the incremental file, most mutants have a verdict, so `--since` mainly limits
the first run on a new branch.

`--since` compares with the commit where the current branch left the ref, as a pull request does. What others added to `main` since is not
a change of your branch. A shallow clone has no such commit: the run then says so and compares with the ref as it is. In GitHub Actions,
`fetch-depth: 0` on `actions/checkout` fetches the history.

## In CI

### Keep the file in the Actions cache

The file belongs to the branch it was made on, like Stryker.NET's per-branch baseline. Restore the newest file
for this branch, fall back to the main branch's, and save a new one after the run:

```yaml
jobs:
  mutation:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x
      - run: dotnet tool install --global dotnet-mutate --prerelease

      - name: Restore incremental file
        uses: actions/cache/restore@v4
        with:
          path: mutate-incremental.json
          key: mutate-${{ github.ref_name }}-${{ github.sha }}
          restore-keys: |
            mutate-${{ github.ref_name }}-
            mutate-${{ github.event.repository.default_branch }}-

      - run: dotnet mutate --incremental --reporter json,html,markdown

      - name: Save incremental file
        if: always()
        uses: actions/cache/save@v4
        with:
          path: mutate-incremental.json
          key: mutate-${{ github.ref_name }}-${{ github.sha }}

      - uses: actions/upload-artifact@v4
        if: always()
        with:
          name: mutation-report
          path: .mutate/mutate-report.*
```

Cache keys cannot be overwritten, so the key carries the commit and `restore-keys` picks the newest one for the
branch. Pull requests can read caches of their base branch, which is what the second restore key is for. To
refresh every verdict on a schedule, run `dotnet mutate --incremental --force` on `main` nightly.

### Commit the file

Committing `mutate-incremental.json` works without any cache, and every clone starts warm. Let a job on `main`
update it, so pull requests do not fight over it:

```yaml
      - run: dotnet mutate --incremental
      - name: Commit the incremental file
        if: github.ref == 'refs/heads/main'
        run: |
          git config user.name "github-actions[bot]"
          git config user.email "41898282+github-actions[bot]@users.noreply.github.com"
          git add mutate-incremental.json
          git diff --cached --quiet || git commit -m "Update mutate-incremental.json [skip ci]"
          git push
```

(The job needs `permissions: contents: write`.) On pull requests, the committed file from the base branch makes
the run test only what the pull request touched; the file it writes there is discarded with the runner.

## From Stryker

| Stryker | mutate.net |
| --- | --- |
| Stryker.NET `--with-baseline`, `baseline` in stryker-config.json | `--incremental`; `migrate` maps `baseline` to `"incremental": true` |
| Stryker.NET baseline providers (disk, Azure file storage, dashboard) | The file itself: commit it or use your CI's cache |
| StrykerJS `--incremental`, `incrementalFile` | `--incremental`, `--incremental-file` / `incrementalFile` |
| StrykerJS `--force` | `--force` |
