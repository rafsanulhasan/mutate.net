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
3. Workers load the project's classes once and fork for each mutant, so each one starts at once in a clean process and runs only the tests
   that reach it. Without `pcntl` and `posix`, and for code that runs while a file is loaded, each mutant gets a new PHP process, which is slower.

Endless loops stop at the [hit limit](loop-detection.md).

## Choosing tests

A test's groups are its `Category`. Names have dots where PHP has `\` and `::`:

```sh
dotnet mutate --project . --test-filter Calculator.Tests.Unit
dotnet mutate --project . --test-filter "Category!=slow"
```

## Mutators

101, 36 of them for RxPHP ([reactive.md](reactive.md)), listed in [mutators.md](mutators.md#php) and by `dotnet mutate list-mutators --language php`. On top of the common ones they change casts,
`??`, `.`, `===`, `foreach` and integers, and unwrap functions such as `trim(x)`.

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language), 4 vCPUs: the Calculator takes 9.4 s against 18.0 s with Infection 0.35.16, the Bank 1 min 54 s against
4 min 3 s.

## Known limits

- Pest, Codeception and PHPSpec are not supported.
- Tests are counted per method. The data sets of a data provider count as one test.
- A mutant with a changed type under `strict_types` can end in a `TypeError`, which counts as a kill.
- The [code coverage](code-coverage.md) in the report needs Xdebug or PCOV. Mutation testing itself needs neither.
- Not tried on Windows or macOS. Windows has no `pcntl`, so every mutant would start its own process there.
