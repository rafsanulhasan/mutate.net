# Mutating LLVM IR

> Experimental, for Linux and macOS. It was tested on Linux x64 only.

clang and rustc turn C, C++ and Rust into LLVM IR before they make machine code. `--llvm` puts the mutants there. You give it the command that
builds your tests; mutate.net runs it once, with its own steps between those of the compiler, and gets test programs that hold every
mutant behind a switch. Each mutant is shown at its line in the source:

```sh
dotnet mutate --llvm "cargo test --no-run"
dotnet mutate --llvm "make -B tests" --llvm-program build/tests
```

Use it for C++ templates and headers as your program really uses them, or when mutate.net cannot work with a project's build. For ordinary Rust, C and C++ projects,
mutating the source finds more kinds of mutants: see [what it cannot do](#what-it-cannot-do).

## What it needs

| Project | Needs |
| --- | --- |
| Rust | cargo, and the LLVM tools of the toolchain: `rustup component add llvm-tools` |
| C and C++ | clang 15 or later (tested with 18), and a build that takes its compiler from `CC` and `CXX`, or calls `clang`, `gcc`, `cc`, `clang++`, `g++` or `c++` by name |

- The command runs in the folder of `--project`, or in the current folder. The sources are looked up there too.
- **For C and C++, the command has to compile everything**, as mutate.net sees only what is compiled while it runs: `make -B`, or a build folder of
  its own. CMake keeps the compiler it found first, so give it a new folder:
  `--llvm "cmake -B build-mutate && cmake --build build-mutate"`. What CMake downloads (`_deps`) has no mutants. The next run may then compile only what changed. gcc is replaced by clang.
- **cargo** builds into a folder of mutate.net's own (`.mutate/llvm`), so your `target` stays as it is. That folder can grow large, and
  you can delete it.
- Debug information is switched on by itself. Optimized builds are fine: the mutants are placed before the compiler optimizes.

## The tests

| Tests | Counted as |
| --- | --- |
| Rust | one test for each `#[test]` |
| C and C++ with GoogleTest | one test for each case |
| Any other program | one test, which passes when it exits with 0 |

mutate.net runs the Rust and GoogleTest programs the build made. If there are none, it takes the only program. With several others, name
yours with `--llvm-program`, a glob relative to the project. It can be repeated.

Every test runs in a process of its own: Rust tests in the folder of their package, others in the folder of the project. Tests run at the same
time: when yours write to the same file or port, use `--concurrency 1 --max-concurrency 1`.

In `mutate.json`:

```json
{
  "project": ".",
  "llvm": "make -B tests",
  "llvmProgram": ["build/tests"]
}
```

## The mutants

There are 26 mutators, all with ids that start with `llvm.`; `dotnet mutate list-mutators --language llvm` and
[mutators.md](mutators.md#llvm-ir) list them. An instruction becomes a mutant only when it comes from a file of the project that is not
a test, and the source has a matching operator at that place. A template that is compiled for several types has one mutant for all of them.

An endless loop ends at the [hit limit](loop-detection.md), which [machine code](native.md) does not have.

### What it cannot do

- Only operators, numbers, `true`, `false` and calls have mutants. `&&`, `||`, strings, and what a language has of its own, such as `?` in
  Rust, are left alone.
- What a C or C++ macro expands to has no mutants: the compiler places it at the line that uses the macro.
- Calls are removed only when the function returns nothing and is one of the project's.
- Code that is never compiled has no mutants: a template or generic function that nobody uses, or a branch of `#if`.
- Shared libraries can hold mutants, but only programs that the build links are run.
- Dependencies, build scripts and procedural macros have no mutants.

## Compared with the other ways

Measured on 4 cores (Linux x64) with the [samples](../samples/README.md), with the build, from an empty `.mutate/llvm`:

| Sample | `--llvm`: mutants tested | Time | Source mutation: mutants tested |
| --- | ---: | ---: | ---: |
| Rust Calculator | 198 | 3.2 s | 378 |
| Rust Bank | 682 | 42 s | 2,116 |

Source mutation makes two to three times as many mutants, so it stays the default. `--llvm` finds about a third more than
[`--native`](native.md) in the same Calculator, mostly numbers, because a change does not have to fit into the bytes of an instruction. The mutants
that both have get the same verdict, except three endless loops, which end at the hit limit here and at the time limit there.

## Security

The build command runs in a shell, as you would run it. Mutated code can do anything the program could do to your files, so run it where you
would run the tests.
