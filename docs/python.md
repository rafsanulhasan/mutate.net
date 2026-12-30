# Python

mutate.net mutates Python projects that are tested with pytest, with the same command, settings and reports as the other languages.

```sh
cd samples/Calculator/python
dotnet mutate --project .
```

On the [Calculator sample](../samples/Calculator/python), with its unit and integration tests, this prints (shortened):

```text
  53% of the cores were busy: running 4 at once from here on (--concurrency fixes the number)
Python coverage: monitoring; instrumented code ran 1.00x the plain time in calibration
Project   calculator
Tests     155, 796 mutants tested, 0 reused from earlier runs
Static    13 static mutants (code that runs once per process): 13 tested against every test, 4.7 s of test time
Stopped   12 mutants stopped by a limit had a second look in 16.5 s: 12 confirmed

Survived:
  calculator/arithmetic.py:66  left == 0 or right == 0 -> left == 0 and right == 0  (logic.or-to-and)
  calculator/arithmetic.py:77  value < 0 -> value <= 0  (rel.lt-to-le)
  ...

Mutants   806: Killed 93.5% (754) · Timeout 0.1% (1) · Hit limit 1.4% (11) · Survived 3.7% (30) · No coverage 1.2% (10)
Not counted as mutants: Compile error 0
Score     95.0% ✅ good: at or above high 80% (covered code: 96.2%)
Code coverage: lines 99.5% (377/379) · branches 100.0% (148/148) · methods 100.0% (53/53)
```

A mutant that never ends can be killed in one run and a hit limit in the next, depending on which test notices it first. Both count as killed, so the total and the
score stay the same.

## What it needs

| | |
| --- | --- |
| Python | 3.10 or later: `MUTATE_PYTHON`, else the project's `.venv` or `venv`, else `python` on the PATH. From 3.12 on, finding the mutants that each test reaches costs less, and the report has line, branch and method coverage |
| Tests | pytest, in the same Python. Tests written with `unittest` run through pytest too |
| Project | A `pyproject.toml` or `setup.py`. Name the file or its folder with `--project` |

mutate.net itself installs nothing into your environment. The tests run as they do in your shell, so install the project's dependencies first.

## How it works

1. The project is copied to `.mutate/python/src`, without version control, virtual environments and caches. Your own files stay as they are.
2. The engine parses each source file with [tree-sitter](https://tree-sitter.github.io) and writes all mutants into the copy at once, each behind a switch:

   ```python
   return ((left * right) if __mutate__(8) else (left / right))
   ```

   Python then compiles the files. A mutant that does not compile is taken out and shown as a compile error.
3. pytest runs all tests once to record which test reaches which mutant.
4. Worker processes start pytest once each and keep it open. For every mutant they run only the tests that reach it and stop at the first that
   fails. Code that runs on import (module level, class bodies, default values) gets a new pytest process for each mutant.

It starts with half as many processes as there are cores, and adds more while the cores sit idle, up to twice their number, for example because tests
wait. `--concurrency` fixes the number.

Endless loops stop at the [hit limit](loop-detection.md).

## How coverage is recorded

| `--python-coverage` | What it does |
| --- | --- |
| `monitoring` (default) | Runs a plain copy of the project under Python's own `sys.monitoring` and goes by the lines that ran. Needs Python 3.12; an older one uses `switch` |
| `switch` | Asks the switches in the changed copy. Slower, but it also sees which part of a line ran, such as the untested half of `a if ok else b` |

In `mutate.json` it is `"pythonCoverage": "switch"`.

## Choosing what is mutated

```sh
dotnet mutate --project . --mutate "calculator/**" --mutate "!calculator/errors.py"
dotnet mutate --project . --exclude-mutator "string.*"
```

`# pragma: no mutate` at the end of a line keeps mutants off it, as with mutmut. `# mutate-disable-line string.*` does it for some of them, and there are
[blocks and more](leaving-mutants-out.md).

These get no mutants by themselves: test files (`test_*.py`, `*_test.py`, `conftest.py` and the folders `test`, `tests` and `testing`), `setup.py`,
`noxfile.py`, the folders `docs`, `build` and `dist`, docstrings, annotations, decorators,
f-strings and `if __name__ == "__main__":` blocks.

## Mutators

123, listed in [mutators.md](mutators.md#python) and by `dotnet mutate list-mutators --language python`: arithmetic, comparisons (`is` and `in` too), logic,
numbers, strings, call arguments, string methods, assignments, `break` and `continue`, `case` and `lambda`. 44 of them are for RxPY
([reactive.md](reactive.md)). They cover every kind that mutmut 3 makes, and code at module and class level, which mutmut leaves alone.

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language), 4 vCPUs, next to mutmut 3.10.0:

| Sample | mutate.net | mutmut | Mutants, mutate.net | mutmut | Score, mutate.net | mutmut |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator | 9.9 s | 53.8 s | 793 | 746 | 95.0% | 94.9% |
| Bank | 4 min 39 s | 5 min 39 s | 9,176 | 8,247 | 84.9% | 85.4% |

Only mutate.net's Calculator time is a median, of 3 runs; the others are single runs. On the Bank mutate.net is ahead because it runs up to 8 processes and
mutmut 4: the tests there wait for a slow store. Held to 4 processes, mutate.net was slower than mutmut.

## What the samples show

The integration tests matter: with the unit tests alone the Calculator scores 83.1%, with both 95.0%. On the
[Bank](../samples/Bank/python) the step is from 33.6% to 84.9%.

## Known limits

- `--test-filter` does not work for Python yet. The run says so and runs all tests; to run fewer, set `testpaths` or `addopts` in the pytest settings.
- Only files that are valid UTF-8 are mutated.
- A mutant that removes or changes a whole statement needs the statement on a line of its own, not after a `;` or on the line of an `if ...:`.
