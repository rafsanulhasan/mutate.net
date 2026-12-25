# C and C++

**Experimental.** C and C++ support is new in preview 8. It was tried on the [samples](../samples/README.md) and small projects, with GCC on
Linux only. Check surprising results, and please [report them](https://github.com/rafsanulhasan/mutate.net/issues).

```sh
dotnet mutate --project CMakeLists.txt     # or the folder
```

## What it needs

| | |
| --- | --- |
| CMake | 3.15 or later: `MUTATE_CMAKE`, else `cmake` on the PATH. The `ctest` beside it lists the tests |
| Compiler | The one CMake finds for the project |
| Tests | Any test program that CTest knows (`enable_testing()` and `add_test`, or `gtest_discover_tests`) |

`--property Name=Value` sets a CMake variable, like `-DName=Value`. It can be repeated:

```sh
dotnet mutate --project . --property CMAKE_CXX_COMPILER=clang++ --property BUILD_TESTING=ON
```

## How it works

1. The folder with the `CMakeLists.txt` is copied, and the engine writes every mutant into the copy, behind a switch.
2. The project's own compiler builds the copy once. A mutant that does not compile is left out and shown as a compile error. The build folder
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

51, listed in [mutators.md](mutators.md#c-and-c-1) and by `dotnet mutate list-mutators --language cpp` (or `c`).

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language), 4 vCPUs, next to Mull 0.40.0, which makes about half as many mutants or fewer:

| Sample | mutate.net | Mull |
| --- | ---: | ---: |
| Calculator, C | 2.1 s | 1.1 s |
| Calculator, C++ | 20.4 s | 14.6 s |
| Bank, C | 54.4 s | 13 min 39 s |
| Bank, C++ | 4 min 6 s | 8 min 21 s |

## Known limits

- Only CMake with CTest. Make, Meson, Bazel and Visual Studio projects are not supported.
- Files outside the folder of the `CMakeLists.txt` (`../shared`) are not copied, so a project that needs them does not build.
- Code in macros is not mutated. A `constexpr` function that the compiler evaluates gets no active mutant there, so such mutants can survive
  although a `static_assert` would notice the change.
- CTest fixtures (`FIXTURES_SETUP`) and `DEPENDS` are ignored: every test has to work on its own.
- The errors of MSVC are read, but that was never tried. Not tried on Windows or macOS.
- The [code coverage](code-coverage.md) in the report needs GCC or Clang, and a second build of the project the first time.
- Assembly files in the project are mutated too: see [assembly.md](assembly.md).
- To test compiled C or C++ for the web, see [wasm.md](wasm.md).
