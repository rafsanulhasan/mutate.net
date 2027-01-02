# Mutants that depend on threads

Some changes only matter when two threads meet at the wrong moment. Then it is luck whether a test notices: the mutant is killed in one run and survives in the next, with any
mutation testing tool. This page says what mutate.net does about that in C# and F#.

## What can go wrong

The Bank's stores keep their items in a `ConcurrentDictionary`, so that two requests can use it at once. Code like this has three kinds of mutants:

- **The change is wrong for one thread too.** Any test that looks at the result finds it, every time.
- **The change takes the protection away**, such as `GetOrAdd` turned into a check and an add. Only two threads inside that code at once show the difference. These are the
  [`property.parallel.*` mutants](property-testing.md#parallel-mutants-do-not-depend-on-luck).
- **The change is an ordinary one in such code**, such as `!=` turned into `==` where an object is taken out of a pool. One thread alone can still get the right answer, and two that
  meet there get the same object.

A verdict that changes from run to run moves the score a little, can turn a build that stands exactly on its `--break-at` red or green, and can be
[reused](incremental.md) in later runs. On two of five large projects it was one mutant each: 1 of 2,006 and 1 of 10,912 ([which ones](real-projects.md#verdicts-that-differ)).

## What mutate.net does

**It holds the moment open.** A `property.parallel.*` mutant waits between its check and its change until a second thread arrives, 20 ms at most. Only a thread that uses
the same dictionary, or the same number, ends the wait. Up to Preview 8 any thread did, so a test that ran beside the right one could close the window too early. For `Exchange` and
`CompareExchange` of types other than whole numbers, it is any thread that updates something of the same type.

**It looks at such survivors once more, with pauses.** At the end of the run, every other survivor in code that works with threads is tested again in a fresh test process. There
each thread gives way to the others (`Thread.Yield`) whenever it reaches the mutant, so that they come between its steps. When a test fails:

1. the same tests run again with the mutant, and one has to fail again. Then they run three times with the same pauses and the **original** code;
2. if they pass all three times, the mutant is killed. Its reason in the reports is "Found when threads pause at the mutant: it only matters when two of them meet there.";
3. otherwise the test fails now and then, or the pauses broke it and not the mutant, and the mutant stays a survivor.

A timeout, a hit limit or a crash in this look proves nothing, because the tests passed before. The mutant stays a survivor.

Mutants that settle their own timing do not get this look: `property.parallel.*` and `property.performance.*`, `parallel.*` and `async.*`. Pauses add nothing there.

The console shows when it starts:

```text
  threads: testing 21 survivors again, with pauses where threads can meet
```

## Which code counts

Code that names a lock, an atomic operation, a shared collection or a thread: `lock`, `volatile`, `Interlocked`, `Volatile`, `Monitor`, `SemaphoreSlim`, `ReaderWriterLockSlim`,
`ConcurrentDictionary` and the other concurrent collections, `Thread`, `ThreadPool`, `Parallel` and others
([the list](../src/Mutate.Core/ThreadingNames.cs)). `Task` and `await` alone do not count, because nearly all asynchronous code has them and most of it shares nothing.

- **C#**: each method, property or constructor on its own. One that uses a field of such a type counts too, when the field is in the same file.
- **F#**: the whole file, and `lock`, `VolatileField` and `MailboxProcessor` count as well.

A wrong guess costs one more run of a survivor's tests. It never changes a verdict.

## What it costs

One run each on Linux with 4 cores and up to 12 test processes:

| Project | Survivors tested again | Time of the look | Time of the whole run |
| --- | ---: | ---: | ---: |
| The whole C# Bank | 4 | 5 s | 237 s |
| The whole F# Bank | 16 | 5 s | 141 s |
| Polly | 36 | 8 s | 367 s |
| YamlDotNet | 40 | 48 s | 2,102 s |

`--timings` shows it as `paused look`. Code without threads costs nothing.

## With the other options

- **Verdicts reused between runs**: a survivor is saved only after its look with pauses, and a kill is saved with its reason.
- **[`--audit`](audit.md)** tests a mutant that was found this way with the same pauses again.
- **A run that is stopped or out of time** keeps the survivors that had no look yet as survivors, and does not save them. The next run tests them again.
- **Mutants of compiled code** (`--il`) do not get the look.

## What can still change

Pauses help where threads meet **at** the mutant. A mutant that changes **when** something runs can still get another verdict, for example one that removes the call that starts a
background task while the test looks at the result. Two such mutants are left in Polly, and a third that needs two calls to end at the same moment ([all three](real-projects.md#verdicts-that-differ)). The Bank has one as well: when the withdrawal in
`AccountService.cs` resumes on the caller's context, its result comes a moment after the form was submitted. The test `A_withdrawal_takes_money_out` looks at once and nearly always fails,
but on a busy machine the result can be there first. It was killed in two of three whole runs and in 6 of 6 runs on its own.

In a test process that is used for many mutants, a mutant can also leave an object in a pool that two threads then share. mutate.net checks for that
([how](static-mutants.md#how-they-are-tested)), but where the next failure is luck too, a wrong kill can pass the check. In eight runs of the
mutants of YamlDotNet's pool, one was killed once by a test that has nothing to do with it, most likely for this reason.

The cure for a test is to wait for the result, not for a time.
