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

Neither counts as a mutant in the total or the score; reports show both on their own.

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
- **Saved results:** a `HitLimit` from an earlier run is reused only while the hit limit is on. With `timeout` the mutant is
  tested again.

## C# and F#

Three more things end with the reason "Hit limit reached", in the modes `both` and `hit-limit`:

- **A loop whose own mutant is not in it.** `while (i < n)` can become endless because of a mutant above the loop, which then runs once. When a run takes longer
  than expected (0.25 s plus three times its tests' normal time), every mutant's place in the code starts to count, and the run stops when one is passed 100 times as
  often as in the whole coverage pass, at least 10,000 times. Before, such a mutant took its whole time limit.
- **Endless recursion.** The mutant's place checks how much of the stack is left, and stops the test before the stack overflows. A stack overflow would end the test
  process.
- **A test beside the one that failed.** When one test has killed the mutant and another is still in an endless loop, that one is stopped the same way. The
  mutant stays killed.

A loop without any mutant in it still takes the time limit.

## PHP

Memory has a limit too, in the modes `both` and `hit-limit`: twice what all tests take without a mutant, and at least 16 MB. A loop that fills an array, or a function that calls
itself without an end, reaches it long before it has run 100 times as often as usual. The report shows a hit limit with the reason "The tests took more than 20 MB of memory".
