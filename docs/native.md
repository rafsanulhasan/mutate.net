# Mutating machine code

> Experimental, and for Linux, macOS (both x64 and Arm64) and Windows (x64). **It has not been tested on a Mac.** The Linux Arm64 part ran in an
> emulated machine only. On Windows 11 it ran on the Rust, C and C++ Calculator and the C++ Bank samples, C and C++ with
> Microsoft's compiler. If you try it, please [say how it went](https://github.com/rafsanulhasan/mutate.net/issues/new?template=test_report.yml).

`--native` mutates a test program that is already compiled, instead of its source code. mutate.net starts the program, changes a few bytes
of its code in memory, and lets it run. Nothing is compiled, and no file is changed or copied (macOS needs [copies](#on-macos)). Each mutant is shown at its line in the
source. In the [Rust Calculator](../samples/Calculator/rust), whose unit tests are the program `unit`:

```sh
CARGO_PROFILE_TEST_OVERFLOW_CHECKS=false cargo test --no-run
dotnet mutate --native "target/debug/build/calculator/**/unit-*"
```

Use it when you want to test what the compiler made, or when a project's build is too special for mutate.net to run. Mutating the source of
Rust, Go, [C and C++](c-and-cpp.md) finds more kinds of mutants: see [what it cannot do](#what-it-cannot-do).

## What a program needs

- **Debug information.** It says which line an instruction comes from. `cargo test` and `go test -c` have it by default; give clang and gcc
  `-g`, and do not strip the program. Without it the run stops and says so. See also [Windows](#on-windows) and [macOS](#on-macos).
- **Its tests**, run in one of these ways:

| Tests | Counted as | How to build |
| --- | --- | --- |
| Rust | one test for each `#[test]` | `cargo test --no-run`. Set `CARGO_PROFILE_TEST_OVERFLOW_CHECKS=false`: otherwise a mutated sum can panic where a release build would go on |
| Go | one test for each `Test...`, `Example...` and `Fuzz...` function (a fuzz test runs its seed inputs) | `go test -c -o calculator.test .` |
| C++ with GoogleTest | one test for each case | with `-g` |
| Any other program | one test, which passes when it exits with 0 | with `-g` |

Every test runs in a process of its own, in the folder of `--project` or in the current folder. The sources are looked up there too. Tests run
at the same time: when yours write to the same file or port, use `--concurrency 1 --max-concurrency 1`.

A glob takes the newest build of each program, since cargo keeps older ones beside it, and skips files that are no programs. In
`mutate.json`:

```json
{
  "project": ".",
  "native": ["target/debug/build/calculator/**/unit-*"]
}
```

A program that was built in another folder, for example in a container, needs relative paths in its debug information: add
`-ffile-prefix-map=$PWD=.` to the compiler's options.

### On Windows

Rust (its `msvc` targets), MSVC and clang-cl write the debug information into a program database, a `.pdb` file. It has to be where the
linker wrote it, or beside the program. `cargo test --no-run` makes one by default; give `cl` and `clang-cl` `/Zi` and `/Od`, or use CMake's
`Debug` configuration. gcc and clang of MinGW with `-g`, and Go, write it into the program as on Linux.

```powershell
$env:CARGO_PROFILE_TEST_OVERFLOW_CHECKS = "false"
cargo test --no-run
dotnet mutate --native "target/debug/**/unit-*"
```

A glob takes `.exe` files only.

The debug runtime of Microsoft's C and C++ compiler (`/MDd`, `/MTd`) opens an error window for a failed assertion, `abort()`, a broken heap and
the checks of `/RTC1`, and then waits for an answer. mutate.net ends such a program within moments and the mutant counts as killed, but the window may
flash on your screen. Programs built with `/MD` or `/MT` and without `/RTC1` open none.

### On macOS

Not tested on a Mac. The parts that do not need one were: programs built for macOS are read and changed on Linux, the signatures of the
changed programs were checked there, and Linux programs ran as copies with the same verdicts as without.

- **Debug information** is in the object files. mutate.net reads `<program>.dSYM` when it is there, and otherwise runs `dsymutil`, which comes
  with Xcode's command line tools. Go writes it into the program.
- **Copies.** macOS lets only signed debuggers into the memory of a program, so each mutant runs as a changed copy, beside the program and with
  a hidden name (`.calculator.mutate-...`). The copies are deleted as the run goes on.
- **Signatures.** Arm64 programs need one, and the copies get theirs corrected. That works for the signature a linker makes, not for one with a
  certificate: `codesign --force --sign - <program>` replaces it.
- **Which tests reach a mutant** is known only roughly, for groups of functions. So a run starts more tests than elsewhere, and some mutants
  that no test reaches count as survived instead of not covered. The score is the same.
- macOS checks each new program at its first start, which takes time. Allowing your terminal under *System Settings > Privacy & Security >
  Developer Tools* [avoids that](https://nexte.st/docs/installation/macos/).

## Build without optimization

An optimizer merges comparisons, unrolls loops and removes code, so fewer mutants are left, and one of them can stand for more, or for
something else, than the operator it is shown at. Unoptimized builds (`-O0`, cargo's test profile) are the ones to use. Go always optimizes, and a
small function that it builds into its callers can have no mutants: `go test -c -gcflags='all=-N -l'` switches that off. Release builds work,
but read their survivors with care: each has the instruction before and after in its description.

## The mutants

There are 26 mutators, all with ids that start with `native.`; `dotnet mutate list-mutators --language native` and
[mutators.md](mutators.md#machine-code) list them. As with [WebAssembly](wasm.md#the-mutants), an instruction becomes a mutant only when it
comes from a file of the project that is not a test, and the source has a matching operator at that place. In the Rust Bank sample that
leaves about 1,000 of 19,585 instructions.

### What it cannot do

Every change has to fit into the bytes of the instruction it replaces:

- `*` on whole numbers becomes `+`, not `/`, and `%` has no mutant.
- A number grows only where the instruction has room for it. Floating-point numbers do not change.
- On Arm64 a 0 that is only stored or compared often has no mutant, since no instruction holds it.
- `a + b` can become `b - a`: a compiler may swap the two sides of a sum, and the machine code does not say which was first.
- On x64 the opposite of a floating-point comparison is also true for NaN: `a < b` becomes `!(a < b)`. On Arm64 it is `a >= b`.
- Of `a > 1 && b < 2` each comparison has its own mutants only when the compiler kept all of them. Otherwise it has none there.
- Lines of assembly files (`.s`, `.S`, `.asm`) have no mutants here, only the C, C++, Rust or Go around them.
  Their source can be mutated: see [assembly.md](assembly.md).
- Calls are removed only when the function returns nothing.
- Go everywhere, and Rust and MSVC on Windows, say which line an instruction comes from, but not which column. The operators of a line are then
  told apart by their order. Where that is not certain, they have no mutants.
- When an operator was compiled to several instructions and one of them cannot change, there is no mutant.

There is no [hit limit](loop-detection.md): counting would need more code in the program. An endless loop ends at the time limit, which takes
longer, and once more in the [second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed). `--loop-detection` changes nothing here.

## Speed

Measured on 4 cores (Linux) with the [samples](../samples/README.md), without the time to build the tests. Medians of 3 runs
on 2026-12-26 ([raw](../bench/results/2026-12-26-native.jsonl)):

| Sample | Mutants tested | Time |
| --- | ---: | ---: |
| Rust Calculator, debug build | 147 | 6.7 s |
| Rust Bank, debug build | 558 | 16.5 s |

Most of the Calculator's time is three endless loops that wait for the time limit. The [WebAssembly run](wasm.md#speed) of the same Calculator
has 145 mutants in common with this one. 142 of them get the same verdict; the other three are endless loops, which the hit limit
stops there.

## Security settings

On Linux mutate.net starts the program under `ptrace`, as a debugger does. Docker allows that by default since Linux 4.8. Where it is forbidden, the
run stops with an error. On Windows it writes into the memory of the programs it starts, and finds out what each test reaches as a debugger;
neither needs administrator rights, but security software may object. Mutated code can do anything the program could do to your files, so run it where you
would run the tests.
