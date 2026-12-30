# PHP

**Experimental.** PHP support is new in preview 8. It was tried on the [samples](../samples/README.md) and small projects, on Linux only.
Check surprising results, and please [report them](https://github.com/rafsanulhasan/mutate.net/issues).

```sh
composer install
dotnet mutate --project composer.json      # or the folder
```

## What it needs

| | |
| --- | --- |
| PHP | 8.1 or later: `MUTATE_PHP`, else `php` on the PATH |
| Tests | PHPUnit 9 or later, installed with Composer |
| Fast runs | The `pcntl` and `posix` extensions, which PHP for Linux and macOS usually has |

Neither Xdebug nor PCOV is needed.

## How it works

1. The project is copied, and the engine writes every mutant of the `autoload` folders in `composer.json` into the copy, behind a switch. PHP's own
   parser checks the result. There is no build.
2. PHPUnit runs the whole suite once and records which test method reaches which mutant.
3. One PHP process loads the project's classes and starts PHPUnit up to its first test. For each mutant it makes a copy of itself (a fork), which
   goes on from there and runs only the tests that reach the mutant. A fork takes a few milliseconds, and the copies share the memory of
   everything that is loaded. When the bootstrap file or a data provider opens a file or a connection, each fork starts PHPUnit itself instead, so
   that no two runs share it.
4. Without `pcntl` and `posix`, and for code that runs while a file is loaded, each mutant gets a new PHP process, which is slower.

Endless loops stop at the [hit limit](loop-detection.md). A mutant that makes the tests take more than twice their usual memory, and more than 16 MB, is stopped
too: that is a loop that fills an array, or a function that calls itself without an end. Reports show it as a hit limit and say how much memory it was.

## Choosing tests

A test's groups are its `Category`. Names have dots where PHP has `\` and `::`:

```sh
dotnet mutate --project . --test-filter Calculator.Tests.Unit
dotnet mutate --project . --test-filter "Category!=slow"
```

## Mutators

148, 36 of them for RxPHP ([reactive.md](reactive.md), not yet tried on a project with RxPHP), listed in [mutators.md](mutators.md#php) and by `dotnet mutate list-mutators --language php`.
On top of the common ones they change casts, `??`, `.`, `===`, `foreach`, integers and default values, and unwrap functions such as `trim(x)`.

Since Preview 9 they include every kind in Infection's default set (0.35.16), such as:

| Code | Mutants |
| --- | --- |
| `public function f()` | `protected function f()`, and `protected` to `private` |
| `match` and `switch` | without one of the arms, or without one of the cases that share code |
| `try` | without a `catch`, without one of its types, without `finally` |
| `[a, b]`, `[...x]` | `[b]`, `x` |
| `a && b` | `!(a && b)`, `!a && b`, `!a && !b` |
| `preg_match('/^a$/i', x)` | without `^`, without `$`, without `i` |
| `mb_strlen(x)`, `bcadd(a, b)` | `strlen(x)`, `a + b` |
| `return x`, `x?->y`, `clone x`, `a ?? throw b` | no `return`, `x->y`, `x`, `a ?? b` |

A mutant that Infection makes and mutate.net does not is one of these:

- It is written another way here, with the same effect: `a ? c : b` is `!a ? b : c`, and `throw x;` is removed instead of turned into `x;`.
- It cannot change what the tests see: `continue` for `break` in a `switch`, where PHP takes both for the same.
- It is a less visible method that the check at its start cannot judge: a generator, a method of a class with `__call` or with a parent that is not in the project or its packages.

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language) with all their tests, next to Infection 0.35.16. All runs were on one machine with 4 vCPUs on Dec 30, with the
code of Preview 9 so far.

Whole runs, first mutate.net and then Infection:

| Sample | Coverage extension | Time, mutate.net | Infection | Processor time, mutate.net | Infection | Peak memory, mutate.net | Infection | Runs each |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Bank | PCOV | **1 min 48 s** | 4 min 36 s | **157 s** | 512 s | **201 MB** | 281 MB | 5 and 3 |
| Bank | Xdebug | **1 min 44 s** | 4 min 55 s | **151 s** | 429 s | **211 MB** | 305 MB | 1 |
| Calculator | PCOV | **14.2 s** | 25.1 s | **31 s** | 91 s | **119 MB** | 131 MB | 5 |
| Calculator | Xdebug | **12.6 s** | 20.9 s | **26 s** | 77 s | **128 MB** | 149 MB | 3 |

mutate.net makes more mutants: 613 against 509 on the Calculator and 4,760 against 3,836 on the Bank. All five runs of each sample gave the same total and the same score, 94.6%
and 78.2%. Memory counts what processes share once, since the copies of one process share most of theirs.

What keeps the runs short and small:

- One process has loaded PHPUnit and the project, and makes a copy of itself for each mutant.
- PCOV and Xdebug are switched off while mutants are tested. PCOV alone makes a loop about five times slower, even when nothing is measured.
- Endless loops and mutants that fill memory [are stopped early](loop-detection.md#php).
- The code coverage is measured before the first mutant is tested, not at the same time, and mutate.net gives memory back that it does not use while the tests run.

The code coverage step, which is one PHPUnit run, measured on its own (Infection's with PCOV and on the Bank on Dec 29):

| Sample | Coverage extension | mutate.net | Infection | Runs each |
| --- | --- | ---: | ---: | ---: |
| Bank | Xdebug | 12.3 s | **8.4 s** | 3 |
| Bank | PCOV | **3.9 s** | 4.5 s | 3 |
| Calculator | Xdebug | 0.75 s | 0.71 s | 3 |
| Calculator | PCOV | **0.18 s** | 0.23 s | 3 |

With Xdebug mutate.net measures branches too, and Infection only lines. All figures are medians. The benchmark of all languages is in
[benchmarks.md](benchmarks.md).

## Known limits

- Pest, Codeception and PHPSpec are not supported.
- No mutants are made in Blade templates (`*.blade.php`), in class constants, and in the default values of properties.
- A method that became `protected` or `private` is still there for `method_exists()`, `is_callable()` and reflection. Only a call from outside fails, with PHP's own message.
- `mutate-disable-next-line` comments have no effect in PHP. Use `--mutate` or `--exclude-mutator`.
- Tests are counted per method. The data sets of a data provider count as one test.
- A mutant with a changed type under `strict_types` can end in a `TypeError`, which counts as a kill.
- The [code coverage](code-coverage.md) in the report needs Xdebug or PCOV. Mutation testing itself needs neither.
- Not tried on Windows or macOS. Windows has no `pcntl`, so every mutant would start its own process there.
