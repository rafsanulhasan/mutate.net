# C and C++

**Experimental.** C and C++ support is new in preview 8. It was tried on the [samples](../samples/README.md) and small projects, mostly with GCC,
on Linux only. Check surprising results, and please [report them](https://github.com/rafsanulhasan/mutate.net/issues).

```sh
dotnet mutate --project CMakeLists.txt     # or the folder
```

## What it needs

| | |
| --- | --- |
| CMake | 3.15 or later: `MUTATE_CMAKE`, else `cmake` on the PATH. The `ctest` beside it lists the tests |
| Compiler | The one CMake finds for the project. C++14 or later needs GCC 9 or Clang 9 or later |
| Tests | Any test program that CTest knows (`enable_testing()` and `add_test`, or `gtest_discover_tests`) |

`--property Name=Value` sets a CMake variable, like `-DName=Value`. It can be repeated:

```sh
dotnet mutate --project . --property CMAKE_CXX_COMPILER=clang++ --property BUILD_TESTING=ON
```

## How it works

1. The folder with the `CMakeLists.txt` is copied, and the engine writes every mutant into the copy, behind a switch.
2. The project's own compiler builds the copy once, as a `Debug` build (change it with `--property CMAKE_BUILD_TYPE=...`), with Ninja when it is on the PATH. A mutant that does not compile is left out and shown as a compile error. The build folder
   stays in the output folder, so the next run builds only what changed.
3. Every test runs once to record which mutants it reaches.
4. Each mutant runs in new processes, with only the tests that reach it, until one fails. So no mutant can harm the run of another one, and
   a crash counts as a kill.

A GoogleTest program is split into its tests, and those that reach a mutant share one process when they also pass together without a mutant.
Any other program is one test, and passes as CTest decides: by its exit code, `WILL_FAIL`, `PASS_REGULAR_EXPRESSION`,
`FAIL_REGULAR_EXPRESSION` or `SKIP_RETURN_CODE`.

Endless loops stop at the [hit limit](loop-detection.md).

## Choosing tests

A test's CTest labels are its `Category`:

```sh
dotnet mutate --project . --test-filter "Category!=integration"
```

## Mutators

51, listed in [mutators.md](mutators.md#c-and-c) and by `dotnet mutate list-mutators --language cpp` (or `c`).

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language), 4 vCPUs, next to Mull 0.40.0, which makes about half as many mutants or fewer:

| Sample | mutate.net | Mull |
| --- | ---: | ---: |
| Calculator, C | 2.2 s | 1.4 s |
| Calculator, C++ | 30.4 s | 16.7 s |
| Bank, C | 54.7 s | 13 min 39 s |
| Bank, C++ | 4 min 53 s | 8 min 38 s |

Measured on 2026-12-27 with preview8, code coverage included. That compiles the project a second time: on another container it added 7 s to a first run
of the C++ Calculator (18.3 s without it) and 0.1 s in C. `--no-code-coverage` leaves it out. Only mutate.net's Calculator times are medians of 3 runs; the
others are single runs.

## Known limits

- Only CMake with CTest. Make, Meson, Bazel and Visual Studio projects are not supported here. For those, [`--llvm`](llvm.md) (with clang)
  and [`--native`](native.md) mutate what their own build makes.
- Files outside the folder of the `CMakeLists.txt` (`../shared`) are not copied, so a project that needs them does not build.
- Not mutated: tests, examples and benchmarks, by the names of their folders and files, code of others (`third_party`, `external`, `extern`, `vendor`, `_deps`),
  and files that end in `.inl`, `.ipp` or `.tpp`. `--mutate` does not bring them back.
- The initial values of global variables are not mutated, nor `static` ones inside functions in C.
- The body of a macro is not mutated. A `constexpr` function that the compiler evaluates gets no active mutant there, so such mutants can survive
  although a `static_assert` would notice the change.
- CTest fixtures (`FIXTURES_SETUP`), `DEPENDS`, `RUN_SERIAL`, `RESOURCE_LOCK`, `TIMEOUT` and `SKIP_REGULAR_EXPRESSION` are ignored: every test has to
  work on its own, and next to others.
- On Windows it ran on both Calculator samples with Visual C++ and Ninja, from a developer prompt: the same 457 and 385 mutants as on Linux, and the compile errors of
  Visual C++ are read. Code coverage is not measured with Visual C++. Not tried on macOS.
- The [code coverage](code-coverage.md) in the report needs GCC or Clang, and a second build of the project the first time.
- Assembly files in the project are mutated too: see [assembly.md](assembly.md).
- To test compiled C or C++ for the web, see [wasm.md](wasm.md).
