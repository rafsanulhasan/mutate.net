# Kill confirmation

A mutant counts as killed when one of its tests fails with the mutant active. If that test also fails without the
mutant (it is flaky, depends on the clock or the network, or on state another test leaves behind), the kill proves
nothing, and the score looks better than it is. `--confirm-kills` checks for that, as Walker's `--confirm-kills`
does.

```powershell
dotnet mutate --confirm-kills                  # run each killing test twice on the original code
dotnet mutate --confirm-kills --confirm-runs 5 # five times, to catch rarer flakiness
```

In `mutate.json`: `"confirmKills": true` and `"confirmRuns": 2`.

## What it does

1. After the mutant phase, every test that killed a mutant runs again on the original code (no mutant active), in a
   fresh test process, `--confirm-runs` times (default 2). Each distinct killing test runs once per round, however
   many mutants it killed; a round stops at its first failure, so a failing test is taken out and the rest run again.
   A round that times out or crashes says nothing about its tests, so its two halves run on their own, until the
   test at fault stands alone.
2. A kill whose test passed every time is **confirmed**: the mutant gets `"killConfirmed": true` in
   `mutate-report.json`.
3. A test that failed on the original code is **flaky**. Each mutant it killed is tested again with its other
   covering tests. If one of them kills it, that test runs on the original code as well: when it passes there, the kill is
   confirmed, and when it fails too, the mutant is tested again without both, and so on. If no
   test is left that kills it, the mutant is `Survived`, with a reason that names the flaky test. A mutant whose only
   test is the flaky one survives too.
4. A test that timed out or crashed on the original code **could not be checked**, and later rounds leave it out. Its
   kills stand, but are not confirmed, and the summary counts them.
5. The console summary gets a `Confirmed` line, and `mutate-report.json` lists the flaky tests under `flakyTests`:

```text
Confirmed 480 kills confirmed on the original code in 0.8 s; no killing test failed without its mutant.
```

This is the Calculator sample with its unit tests. When a test is flaky, the line names it and says how many mutants were tested again without it, and how many
of them survive now.

## Cost

One fresh test process per round and per flaky test found, and up to two for each time a round is split, running only the distinct killing tests, usually far fewer
than the killed mutants. On the Calculator sample, 480 kills were confirmed in 0.8 s.

## Notes

- It works in every language: the check runs the tests with mutant id 0, which no mutant has.
- When 30 splits did not find every test at fault, the tests still in doubt count as not checked, so a check in which
  everything hangs ends.
- C# warm hosts already run killing tests again with no mutant active, in the same host, to catch a host an earlier
  mutant broke (see the README's notes on consistency). `--confirm-kills` adds a check in a fresh process, which also
  catches tests that fail on their own.
- Mutants whose verdict came from the result cache or the incremental file are not checked again.
