# Checking the verdicts

A mutation score is only worth something when its verdicts are right. `--audit <percent>` checks a share of them: after the run it tests those mutants again in the
slowest and plainest way, and reports every one that ends differently.

```powershell
dotnet mutate --audit 5             # test 5% of the mutants again
dotnet mutate --audit 100 --force   # test all of them again, none reused from an earlier run
```

In `mutate.json`: `"audit": 5`. It works in every language, and it is off by default.

## What it does

A normal run is fast because it does as little as it can. It keeps the test processes, runs only the tests that reach the mutant, stops at the first
failure, and takes a verdict from an earlier run when nothing it depends on has changed. The audit does none of that:

1. It takes the given share of the mutants of **every outcome** (killed, survived, no coverage, hit limit, timeout, unconfirmed), and of verdicts from earlier runs apart from
   new ones: at least one of each. Compile errors and ignored mutants have no verdict to check.
2. It runs every test on the original code, in a fresh process. A test that fails there or does not finish is left out, and named.
3. It tests each mutant with **every** test, in a **fresh process** of its own. One that a limit stops gets a [second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) here too.
   One that was found [with pauses](racing-tests.md) is tested with them again.
4. A mutant that ends differently is tested once more. If it ends differently again, the verdict is wrong or depends on something that changes between processes.
   If not, the tests do not always do the same, and the report says so.

Killed, hit limit and timeout count as the same here: the tests noticed the mutant. So do survived and no coverage: they did not.

The audit changes no verdict, no score and no exit code. A verdict it could not repeat is not saved for later runs, so the next run tests that mutant again.

## What it reports

The Bank's `Bank.Application` with its unit and integration tests, at 10%:

```text
Audit     349 mutants tested again with every test in a fresh process, 0 of them with a verdict from an earlier run: no difference.
```

Below that line stands every mutant that ended differently, with both outcomes and the test that failed. The Markdown and HTML reports show the
same. `mutate-report.json` has an `audit` object that names every mutant in the sample:

| Field | Meaning |
| --- | --- |
| `percent` | The share asked for. |
| `mutants` | One entry per mutant tested again: `id`, `file`, `line`, `mutator`, `status` (the run's verdict), `reused`, `auditStatus`, `outcome` (`Agrees`, `Differs` or `Unsteady`) and `killingTest`. |
| `leftOut` | The tests that were left out, because they fail without a mutant too. |
| `problem` | Why it tested fewer mutants than asked for, or none. |

## Cost

Every mutant costs a fresh process and all tests that run before one fails, so 100% is for small projects. Measured on 4 cores, with nothing reused: all 604 mutants of the C# Calculator
with its unit tests, run and audit together, took 90 s. The Bank's `Bank.Application` with 453 tests, at 10%, took 3 min 17 s, of which about 2 min was the audit.

## When it finds something

- **Killed, but survived in the audit:** most often a test that leaves something behind for the next one, or one that fails now and then.
  [`--confirm-kills`](kill-confirmation.md) names tests that fail without a mutant.
- **Survived or no coverage, but killed in the audit:** the killing test does not always reach the mutant, for example because another test filled a cache
  first. The report names the test.
- **A verdict from an earlier run:** something changed that mutate.net does not see. See [what is not seen](incremental.md#what-is-not-seen).

If your tests are steady and mutate.net's verdict is still wrong, please report it: that is a bug.
