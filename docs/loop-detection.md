# Mutants that never end: hit limit and timeout

A mutant can turn a loop endless, or make a test wait for something that never comes. Two limits stop such mutants, in every
language. [Machine code](native.md) (`--native`) has only the timeout. The coverage pass, which runs your tests without a mutant, measures what is normal for both.

| | Hit limit | Timeout |
| --- | --- | --- |
| Counts | How often the mutant's code runs | Time on the clock |
| Limit | 100 × the coverage pass's count, at least 1,000 | 1.5 × the covering tests' normal time, plus 5 s |
| Catches | Endless loops, almost at once | Anything that hangs, a deadlock or an `await` that never completes included |
| Reported as | `HitLimit` | `Timeout` |
| Change it with | `--hit-limit-factor` (`hitLimitFactor`) | `--timeout-factor`, `--timeout-ms` (`timeoutFactor`, `timeoutMs`) |

## The second look: killed, survived or unconfirmed

A limit that stops a mutant proves nothing yet. The machine may have been busy, or the mutant may only have made a loop longer: 4,000 passes instead of 10 are
past the hit limit too. So when every mutant has been tested, the stopped ones are tested once more, with higher limits:

- **Stopped by the hit limit:** the limit is 100 times higher (10 times where it was above 100,000 already). A loop that has not reached it 2 seconds after
  its tests should have ended is stopped by the clock, which then confirms it. In C#, F#, JavaScript and TypeScript the clock seldom has to: past a tenth of
  the raised limit, the loop has 1.5 times its tests' normal time plus half a second to end, and then stops itself. The test process stays, and the next
  mutant need not wait for a new one. The runners Karma, Tap and `command` still use the clock.
- **Stopped by the clock:** the tests run in a new process with twice the time. If the clock stops them again, the same tests run without the mutant,
  beside the other second looks. When they are slow right now too, the mutant gets another try with three times what they took. Tests with threads of their own
  have [10 seconds more](property-testing.md) the first time instead of 5, because the machine may be busy. The second time measures that, so they have 5 like all others.

| In the second look | The mutant is | In the score |
| --- | --- | --- |
| it is stopped again, and its tests end without it | `HitLimit` or `Timeout`, as the first time | Yes, it counts as killed |
| a test fails | `Killed` | Yes, killed |
| every test passes | `Survived` | Yes, survived |
| its tests do not end without it either, or the test process fails | `Unconfirmed` | No, it is counted apart |

A run that ends before the second look, by Ctrl+C or a `--time-budget`, leaves the mutant `Unconfirmed` too. The next run tests it again.

One kind of mutant is judged differently: a [`ConfigureAwait`](configure-await.md) mutant that only makes its tests wait forever counts as survived. It changes
where the code goes on after an `await`, and a test that just hangs did not check that.

The run prints how the second looks ended, and the reports have the same figures. This is the whole C# Calculator:

```text
Stopped   52 mutants stopped by a limit had a second look in 11.3 s: 48 confirmed, 4 killed
```

The second looks come at the end, several at once like the other mutants. In a project with many endless loops they take a good part of the run: on
the Calculator about 7 s of 25 s in C#, 8 s of 45 s in TypeScript, and about half of the run in Python.

**The score** is (killed + confirmed timeouts + confirmed hit limits) ÷ (those + survived + no coverage). Up to preview8, timeouts and hit limits were outside the
score. The reports say which rule they follow: `scoringRule` is 2 for this one, and 1 or missing for the old one. See
[Moving from preview8](#moving-from-preview8) for what that means for `--break-at`.

## Choosing: `--loop-detection`

`--loop-detection <mode>`, or `"loopDetection"` in `mutate.json`. The command line wins.

| Mode | What stops a mutant |
| --- | --- |
| `both` (default) | Both limits watch the same run. The first one reached stops it. |
| `hit-limit` | The hit limit. The timeout is raised to 2 minutes, so slow tests are not cut short but a deadlock still cannot hang the run. |
| `timeout` | The timeout alone. Hits are not limited, so each endless loop takes its whole time limit. |

```bash
dotnet mutate --loop-detection hit-limit
```

Use `hit-limit` when a slow or busy machine makes slow tests end as timeouts. Each deadlock then keeps one test host busy
for 2 minutes, so prefer `both` with a higher `--timeout-ms` for code with locks or a lot of `async`.

## With the other options

| | `both` | `hit-limit` | `timeout` |
| --- | --- | --- | --- |
| `--hit-limit-factor` | Used. 0 turns the hit limit off, the same as `timeout`. | Used. 0 is an error. | Not used. Giving both on the command line is an error; a `hitLimitFactor` in `mutate.json` is ignored. |
| `--timeout-factor`, `--timeout-ms` | Used | Used only if they give more than 2 minutes, and for mutants whose hits cannot be counted | Used |

- **Hits cannot be counted** when a plain test command (`--test-runner command`) runs the code in a browser or in Node.js
  before 20.16 or 22.3. Those mutants keep the normal timeout in `hit-limit` too.
- **C# and F#:** a run whose tests keep finishing is slow, not stuck, and gets up to three times the time limit.
- **Saved results:** confirmed hit limits and timeouts are kept for the next run, `Unconfirmed` is not. A `HitLimit` is reused only while the hit limit is on;
  with `timeout` the mutant is tested again. After a change to `--timeout-factor` or `--timeout-ms` every mutant is tested again.

## JavaScript and TypeScript

With Vitest, Jest, Mocha, Jasmine and Cucumber, a loop whose own mutant is not in it ends as in C#: when a run takes longer than expected (0.25 s plus three
times its tests' normal time), every mutant's place in the code starts to count, and the run stops when one is passed 100 times as often as in the whole
coverage pass, at least 10,000 times. A loop without any mutant in it, and every such loop with Karma, Tap or `command`, takes the time limit.

## C# and F#

More things end with the reason "Hit limit reached", in the modes `both` and `hit-limit`:

- **A loop whose own mutant is not in it.** `while (i < n)` can become endless because of a mutant above the loop, which then runs once. When a run takes longer
  than expected (0.25 s plus three times its tests' normal time), every mutant's place in the code starts to count, and the run stops when one is passed 100 times as
  often as in the whole coverage pass, at least 10,000 times. Before, such a mutant took its whole time limit.
- **Endless recursion.** The mutant's place checks how much of the stack is left, and stops the test before the stack overflows. A stack overflow would end the test
  process. Where that happens all the same, through code without a mutant or a guard, the runtime says so as the process ends, and the mutant has the same reason.
- **Memory without end.** A loop that collects something can fill the memory of the machine in seconds, long before a time limit. The coverage pass measures how much memory
  a test process takes without a mutant. One that takes more than four times that with a mutant, and more than 2 GB (a quarter of the memory on a machine with less than 8 GB), is stopped.
- **A test beside the one that failed.** When one test has killed the mutant and another is still in an endless loop, that one is stopped the same way. The
  mutant stays killed.
- **A loop, or a method that calls itself, without any mutant in it,** such as one in a file that `--mutate` leaves out. mutate.net adds guards to the mutated
  assembly: every loop counts its passes, and every method that can call itself counts its calls and checks the stack. They too count only when a run takes longer
  than expected, with a limit of 100 times the count of the whole coverage pass, at least 10,000, so a long loop that is correct has a limit that fits it.

`mutate-report.json` says in `stoppedBy` what stopped a mutant: `hit limit`, `loop watch` (another mutant's place), `loop guard`, `recursion`, `memory limit` or `time limit`.

`--no-guards` (`"guards": false`) leaves the guards out. A loop without a mutant then takes the time limit, and endless recursion without one ends the test process, which mutate.net then has to replace.

## PHP

Two more things end with a hit limit, in the modes `both` and `hit-limit`:

- **An endless loop elsewhere.** The mutant leaves out a check, and a loop after it never ends. The mutant's own code runs once, but that of other mutants in the
  loop runs without end. The test is stopped when the code of the other mutants has run 100 times as often as usual, and at least 100,000 times.
- **Memory.** The tests may take twice what all tests take without a mutant, and at least 16 MB. A loop that fills an array, or a function that calls itself without
  an end, often reaches that first. The report shows the reason "The tests took more than 20 MB of memory", and `stoppedBy` is
  `hit limit`. The
  [second look](#the-second-look-killed-survived-or-unconfirmed) gives such a mutant a quarter more.

Only half of the cores take second looks at the same time, because most of these mutants fill memory until they are stopped.

## Moving from preview8

- **The score can change without a change to your code or tests.** Confirmed timeouts and hit limits now raise it, and a longer loop that your tests let pass is a
  survivor that you did not see before. The total is higher by both.
- **Check `--break-at`** (`thresholds.break`): look at the score of the first run and set it again. If it sits just under your old score, it may be lower than it
  should be now. A score under it fails the run with exit code 3 as before.
- **Read the unconfirmed count.** The line on the threshold names it, so that a pass does not hide it. When it is not 0, raise `--timeout-ms`, or find the test that
  does not end without a mutant either.
- **The first run tests everything once.** Saved verdicts of preview8 have no second look, so they are not used.
- **Scripts that read the JSON:** `timeout` and `hitLimit` moved from `notCounted` to `counts`, `unconfirmed` is new in `notCounted`, and `scoringRule` says which
  rule the score follows. See [agent-output.md](agent-output.md).
- **The dashboard:** update it before the tool. Reports that it has already keep the score they came with, and the chart marks where the rule changes.
- **Do not compare scores across the change.** [The two samples](benchmarks.md#the-two-samples-in-every-language) are measured with the new rule; the tables of older versions in these docs follow the old one.
