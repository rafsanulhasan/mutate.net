# Mutating WebAssembly

> Experimental. Check surprising results, and please
> [report them](https://github.com/rafsanulhasan/mutate.net/issues).

`--wasm` mutates a compiled WebAssembly module instead of its source code. mutate.net changes the instructions, runs the tests
that are in the module in a runtime of its own, and shows each mutant at its line in the source:

```sh
CARGO_PROFILE_TEST_OVERFLOW_CHECKS=false cargo test --no-run --target wasm32-wasip1   # build the tests as WebAssembly
dotnet mutate --wasm "target/wasm32-wasip1/**/*.wasm"
```

Use it for Rust, C and C++ code that ships as WebAssembly, when you want to test what the compiler made for that target. Nothing is
compiled again: every mutant is in one copy of the module, behind a switch. No other tool is needed for the run, and no Node.js or
browser.

## What a module needs

- **Debug information.** It says which line an instruction comes from. `cargo test` has it by default; give clang and Emscripten `-g`, and
  do not strip the module. Without it the run stops and says so.
- **Its tests.** The module has to be a WASI program (preview 1, with a `_start` function):
  - a Rust test binary, where every test counts on its own, or
  - any other program, which is one test. It passes when it exits with 0.
- **No other imports.** A module that calls JavaScript functions, a browser or a host of its own cannot run here. Test the logic in a
  module without them.

The sources are looked up in the folder of `--project`, or in the current folder. The tests can read the files in that folder, and
cannot write them.

| Language | How to build | |
| --- | --- | --- |
| Rust | `cargo test --no-run --target wasm32-wasip1` | Set `CARGO_PROFILE_TEST_OVERFLOW_CHECKS=false`: otherwise a mutated sum can panic where the shipped module would go on. mutate.net warns about it |
| C | `emcc -g -sSTANDALONE_WASM src/*.c tests/main.c -o tests.wasm` | `-O1` or higher leaves fewer mutants, since the compiler merges or removes code |
| C++ | the same with `em++` | With exceptions, add `-fwasm-exceptions -sWASM_LEGACY_EXCEPTIONS=0`. The older form of WebAssembly exceptions does not run |
| Go | Not possible | Go's compiler writes no line information into a `.wasm` file. [Mutate the source](../README.md) instead. TinyGo is untested |
| C# (Blazor) | Not useful | See [below](#blazor-webassembly) |

A glob takes the newest build of each module, since cargo keeps older ones beside it. In `mutate.json`:

```json
{
  "project": ".",
  "wasm": ["target/wasm32-wasip1/**/*.wasm"]
}
```

A module that was built in another folder, for example in a container, needs relative paths in its debug information: add
`-ffile-prefix-map=$PWD=.` to the compiler's options.

## The mutants

There are 26 mutators, all with ids that start with `wasm.`; `dotnet mutate list-mutators --language wasm` and
[mutators.md](mutators.md#webassembly) list them. They change arithmetic, bitwise operators, comparisons, `!`, `-`, booleans and numbers, and
remove calls of functions that return nothing.

A compiler adds many instructions that nobody wrote: address arithmetic, bounds checks, code of the standard library. Mutants there would
only be noise. So an instruction becomes a mutant only when

- it comes from a file of the project, and not from a test, and
- the source has a matching operator at that place, such as a `<` for a "less than" instruction.

In the Rust Bank sample that leaves 1,414 of 33,561 instructions. Copies of the same code (generics, inlined functions, a second test
module) are one mutant, which changes all of them.

What the compiler removed cannot be mutated, and what it rewrote may be missing. The [Rust mutators](mutators.md#rust) find more in the same
source: they also replace function bodies and match arms.

## Verdicts

Every test runs in an instance of its own, so nothing a mutant does can reach another test. An endless loop stops at the
[hit limit](loop-detection.md), and a test that waits forever stops at the time limit. When a mutant makes one test endless and another one
fail, it is killed, whatever the order.

A verdict is kept for the next run while the module is the same file. After any change to it, all mutants run again.

## Speed

Measured on 4 cores (Linux) with the [samples](../samples/README.md), without the time to build the module:

| Sample | Mutants tested | Time |
| --- | ---: | ---: |
| Rust Calculator, debug build | 174 | 2.5 s |
| Rust Bank, debug build | 698 | 29 s |

The sample's module builds in 1.7 s for the Calculator. The Rust Bank takes [77 s](benchmarks.md#the-two-samples-in-every-language) when mutated in its source, but that is not the same set
of mutants, so the two times do not compare one to one.

## Blazor WebAssembly

C# in a Blazor WebAssembly app is not WebAssembly code:

- In a normal publish, the `.wasm` file of an assembly is a wrapper around its IL, which an interpreter runs. It has almost no code to
  mutate.
- With AOT, all C# is compiled into `dotnet.native.wasm`, but without information that leads back to a C# line, and one publish of a small
  app takes minutes.

Mutate the C# instead: the [Blazor mutators](blazor.md) with bUnit tests cover the components, and `--il` covers the IL. Tests can also run inside WebAssembly: see [platforms.md](platforms.md#tests-that-run-inside-webassembly).
